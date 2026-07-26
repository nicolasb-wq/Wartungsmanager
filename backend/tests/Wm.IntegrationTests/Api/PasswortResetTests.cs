using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// TIEFENPRÜFUNG P-05 / P-14 — Passwort-Reset durch den Admin.
///
/// P-14: Der Reset setzte früher NUR den Passwort-Hash. Der Refresh-Token des Betroffenen
/// (30 Tage gültig) lief weiter und lieferte unbegrenzt frische Access-Tokens — der
/// Standardreflex auf eine Kontoübernahme war damit wirkungslos. Jetzt werden in derselben
/// Transaktion alle offenen Sitzungen widerrufen und der Vorgang wird auditiert.
/// </summary>
public sealed class PasswortResetTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private const string AltesPw = "techniker-123456";
    private const string NeuesPw = "ganz-neues-passwort-99";

    private async Task<(HttpClient Admin, Guid UserId, string Email, HttpClient Session)> SeedAsync()
    {
        var admin = await RegisterClientAsync();
        var email = $"tech-{Guid.NewGuid():N}@test.de";
        var created = await (await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Techniker", role = "technician", password = AltesPw }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var userId = created.GetProperty("id").GetGuid();

        // Offene Sitzung des Technikers (Refresh-Cookie im HttpClient-Handler).
        var session = Factory.CreateClient();
        var login = await session.PostAsJsonAsync("/api/v1/auth/login", new { email, password = AltesPw });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (admin, userId, email, session);
    }

    [Fact]
    public async Task Reset_beendet_die_offenen_Sitzungen_des_Benutzers()
    {
        var (admin, userId, _, session) = await SeedAsync();

        // Vorher: Die Sitzung lässt sich erneuern.
        Assert.Equal(HttpStatusCode.OK,
            (await session.PostAsJsonAsync("/api/v1/auth/refresh", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PostAsJsonAsync($"/api/v1/users/{userId}/password", new { password = NeuesPw })).StatusCode);

        // Nachher: Derselbe Refresh-Token ist widerrufen — die Sitzung ist tot.
        var nachher = await session.PostAsJsonAsync("/api/v1/auth/refresh", new { });
        Assert.NotEqual(HttpStatusCode.OK, nachher.StatusCode);
    }

    [Fact]
    public async Task Nach_dem_Reset_gilt_nur_noch_das_neue_Passwort()
    {
        var (admin, userId, email, _) = await SeedAsync();
        await admin.PostAsJsonAsync($"/api/v1/users/{userId}/password", new { password = NeuesPw });

        var mitAlt = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await mitAlt.PostAsJsonAsync("/api/v1/auth/login", new { email, password = AltesPw })).StatusCode);

        var mitNeu = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK,
            (await mitNeu.PostAsJsonAsync("/api/v1/auth/login", new { email, password = NeuesPw })).StatusCode);
    }

    [Fact]
    public async Task Reset_wird_im_Audit_Protokoll_vermerkt()
    {
        var (admin, userId, _, _) = await SeedAsync();
        await admin.PostAsJsonAsync($"/api/v1/users/{userId}/password", new { password = NeuesPw });

        var page = await admin.GetFromJsonAsync<JsonElement>("/api/v1/audit");
        var actions = page.GetProperty("items").EnumerateArray()
            .Select(e => e.GetProperty("action").GetString()).ToList();
        Assert.Contains("user.password_reset", actions);
    }

    [Fact]
    public async Task Zu_kurzes_Passwort_wird_abgelehnt()
    {
        var (admin, userId, _, _) = await SeedAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PostAsJsonAsync($"/api/v1/users/{userId}/password", new { password = "kurz" })).StatusCode);
    }

    [Fact]
    public async Task Techniker_darf_kein_fremdes_Passwort_setzen()
    {
        var (admin, userId, email, _) = await SeedAsync();
        var tech = Factory.CreateClient();
        var token = (await (await tech.PostAsJsonAsync("/api/v1/auth/login", new { email, password = AltesPw }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        tech.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PostAsJsonAsync($"/api/v1/users/{userId}/password", new { password = NeuesPw })).StatusCode);
    }
}
