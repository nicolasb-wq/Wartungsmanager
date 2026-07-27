using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Wm.Api.Feed;
using Wm.Domain.Maintenance;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Z-5 (Erstprüfung, umgesetzt in Etappe 6) — Ablauf und Widerruf des login-losen
/// Verschiebe-Links, gegen die ECHTE API und eine echte Datenbank.
///
/// Der Befund war: Der Token war ein reines HMAC über die Aufgaben-Id, ohne Ablauf und ohne
/// Widerruf. Wer den Link einmal hatte — weitergeleitete Mail, Postfach-Backup, Blick über
/// die Schulter — konnte die Termindaten dieses Kunden auf unbestimmte Zeit einsehen, und es
/// gab keinen Weg, das abzustellen. Der Link ist unauthentifiziert; er ist die einzige
/// Sicherung dieses Pfades.
///
/// Die Unit-Tests prüfen die Entscheidungslogik. Hier wird geprüft, dass sie auch WIRKT:
/// dass der Endpunkt die Spalte setzt, dass der öffentliche Pfad danach zumacht, und dass
/// ein fremder Betrieb daran nicht drehen kann.
/// </summary>
public sealed class VerschiebeLinkTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Das Geheimnis AUS DEM HOST holen — im Test würfelt er es je Prozessstart.
    /// Eine feste Konstante ergäbe Token, die der Server zu Recht ablehnt; die Tests wären
    /// dann grün aus dem falschen Grund (die „muss abgelehnt werden"-Fälle jedenfalls).</summary>
    private byte[] Secret => Factory.Services.GetRequiredService<FeedOptions>().Secret;

    /// <summary>Legt Kunde → Objekt → Anlage → Plan an und liefert die erzeugte Aufgabe.</summary>
    private static async Task<Guid> AufgabeAnlegenAsync(HttpClient c)
    {
        var customer = await IdAsync(c, "/api/v1/customers",
            new { displayName = "Kundin", email = (string?)null, emailConsent = false });
        var property = await IdAsync(c, $"/api/v1/customers/{customer}/properties",
            new { label = "Objekt", street = "Weg 1", postalCode = "20095", city = "Hamburg" });
        var asset = await IdAsync(c, $"/api/v1/properties/{property}/assets", new { label = "Therme" });

        // Letzte Wartung 13 Monate her ⇒ der Plan erzeugt sofort eine fällige Aufgabe.
        var last = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-13));
        var plan = await c.PutAsJsonAsync($"/api/v1/assets/{asset}/plan",
            new { intervalMonths = 12, preferredMonth = (int?)null, lastCompletedOn = last }, Json);
        plan.EnsureSuccessStatusCode();

        var tasks = await c.GetFromJsonAsync<JsonElement>("/api/v1/tasks");
        var task = tasks.EnumerateArray().First(t => t.GetProperty("assetLabel").GetString() == "Therme");
        return task.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> IdAsync(HttpClient c, string url, object body)
    {
        var r = await c.PostAsJsonAsync(url, body, Json);
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>Die ÖFFENTLICHE Seite: 200 = Link lebt, 404 = Link tot.</summary>
    private Task<HttpResponseMessage> OeffentlichAsync(HttpClient c, string token)
        => c.GetAsync($"/reschedule/{token}");

    [Fact]
    public async Task Widerruf_macht_bereits_verschickte_Links_sofort_tot()
    {
        var (c, _) = await RegisterAsync();
        var task = await AufgabeAnlegenAsync(c);
        var alterLink = RescheduleToken.Create(task, Secret, DateTimeOffset.UtcNow.AddDays(-3));

        // Vorher: der Link funktioniert (sonst prüft der Rest nichts).
        Assert.Equal(HttpStatusCode.OK, (await OeffentlichAsync(c, alterLink)).StatusCode);

        var widerruf = await c.PostAsync($"/api/v1/tasks/{task}/reschedule-link/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, widerruf.StatusCode);

        // Nachher: tot — und zwar mit demselben 404 wie ein erfundener Token, ohne Hinweis
        // darauf, dass es die Aufgabe gibt.
        Assert.Equal(HttpStatusCode.NotFound, (await OeffentlichAsync(c, alterLink)).StatusCode);
    }

    [Fact]
    public async Task Nach_dem_Widerruf_funktioniert_ein_NEU_ausgestellter_Link_wieder()
    {
        var (c, _) = await RegisterAsync();
        var task = await AufgabeAnlegenAsync(c);
        (await c.PostAsync($"/api/v1/tasks/{task}/reschedule-link/revoke", null)).EnsureSuccessStatusCode();

        // Die nächste Erinnerungs-Mail stellt einen frischen Link aus — der muss gehen,
        // sonst wäre der Widerruf eine Einbahnstraße und die Aufgabe für immer gesperrt.
        var neuerLink = RescheduleToken.Create(task, Secret, DateTimeOffset.UtcNow.AddSeconds(2));
        Assert.Equal(HttpStatusCode.OK, (await OeffentlichAsync(c, neuerLink)).StatusCode);
    }

    [Fact]
    public async Task Widerruf_blockiert_auch_das_Eintragen_eines_Wunschtermins()
    {
        var (c, _) = await RegisterAsync();
        var task = await AufgabeAnlegenAsync(c);
        var link = RescheduleToken.Create(task, Secret, DateTimeOffset.UtcNow.AddDays(-1));
        (await c.PostAsync($"/api/v1/tasks/{task}/reschedule-link/revoke", null)).EnsureSuccessStatusCode();

        var schreiben = await c.PostAsJsonAsync($"/reschedule/{link}",
            new { date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)) }, Json);
        Assert.Equal(HttpStatusCode.NotFound, schreiben.StatusCode);
    }

    [Fact]
    public async Task Abgelaufener_Link_wird_abgewiesen()
    {
        var (c, _) = await RegisterAsync();
        var task = await AufgabeAnlegenAsync(c);

        // 91 Tage alt bei 90 Tagen Lebensdauer.
        var alt = RescheduleToken.Create(task, Secret, DateTimeOffset.UtcNow.AddDays(-91));
        Assert.Equal(HttpStatusCode.NotFound, (await OeffentlichAsync(c, alt)).StatusCode);

        // Gegenprobe: 89 Tage alt ⇒ gilt noch. Ohne die wäre nicht belegt, dass die
        // Ablehnung am ALTER liegt und nicht daran, dass v2-Token generell scheitern.
        var frisch = RescheduleToken.Create(task, Secret, DateTimeOffset.UtcNow.AddDays(-89));
        Assert.Equal(HttpStatusCode.OK, (await OeffentlichAsync(c, frisch)).StatusCode);
    }

    [Fact]
    public async Task Alt_Token_gilt_in_der_Uebergangsfrist_aber_nicht_nach_einem_Widerruf()
    {
        var (c, _) = await RegisterAsync();
        var task = await AufgabeAnlegenAsync(c);
        var alt = RescheduleToken.CreateLegacy(task, Secret);

        // Übergangsfrist läuft (Standard) ⇒ bereits verschickte Mails bleiben brauchbar.
        Assert.Equal(HttpStatusCode.OK, (await OeffentlichAsync(c, alt)).StatusCode);

        // Nach einem Widerruf ist er tot: er kann nicht belegen, wann er ausgestellt wurde,
        // und würde man ihm im Zweifel glauben, wäre der Widerruf wertlos.
        (await c.PostAsync($"/api/v1/tasks/{task}/reschedule-link/revoke", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await OeffentlichAsync(c, alt)).StatusCode);
    }

    [Fact]
    public async Task Fremder_Betrieb_kann_den_Link_einer_anderen_Aufgabe_nicht_widerrufen()
    {
        var (b, _) = await RegisterAsync();
        var task = await AufgabeAnlegenAsync(b);
        var (a, _) = await RegisterAsync();          // anderer Betrieb

        var angriff = await a.PostAsync($"/api/v1/tasks/{task}/reschedule-link/revoke", null);
        Assert.Equal(HttpStatusCode.NotFound, angriff.StatusCode);

        // Gegenprobe: der Link des Opfers lebt weiter — der Angriff war folgenlos.
        var link = RescheduleToken.Create(task, Secret, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.OK, (await OeffentlichAsync(b, link)).StatusCode);
    }

    [Fact]
    public async Task Techniker_darf_nicht_widerrufen()
    {
        var (admin, _) = await RegisterAsync();
        var task = await AufgabeAnlegenAsync(admin);

        var email = $"tech-{Guid.NewGuid():N}@test.de";
        (await admin.PostAsJsonAsync("/api/v1/users", new
        {
            email, displayName = "Monteur", role = "technician",
            password = "passwort-123456", weeklyCapacity = (int?)null,
        }, Json)).EnsureSuccessStatusCode();

        var tech = Factory.CreateClient();
        var login = await tech.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = "passwort-123456" }, Json);
        login.EnsureSuccessStatusCode();
        tech.DefaultRequestHeaders.Authorization = new("Bearer",
            (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());

        var resp = await tech.PostAsync($"/api/v1/tasks/{task}/reschedule-link/revoke", null);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }
}
