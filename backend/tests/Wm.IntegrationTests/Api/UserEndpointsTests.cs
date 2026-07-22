using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>AP 2.x — Benutzerverwaltung: /me, Users-CRUD (admin-only), RLS, Selbst-Schutz.</summary>
public sealed class UserEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static object NewUser(string email, string role = "technician") => new
    {
        email, displayName = "Max Techniker", role, password = "techniker-123456",
    };

    [Fact]
    public async Task Me_liefert_Rolle_des_eingeloggten_Nutzers()
    {
        var client = await RegisterClientAsync();
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal("API-Testbetrieb", me.GetProperty("orgName").GetString());
    }

    [Fact]
    public async Task Admin_legt_Techniker_an_der_dann_zuweisbar_und_login_faehig_ist()
    {
        var admin = await RegisterClientAsync();
        var email = $"tech-{Guid.NewGuid():N}@test.de";

        var created = await admin.PostAsJsonAsync("/api/v1/users", NewUser(email));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var techId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Erscheint in der Benutzerliste UND als Techniker (für Zuweisung/Terminierung).
        var users = await admin.GetFromJsonAsync<JsonElement>("/api/v1/users");
        Assert.Equal(2, users.GetArrayLength());   // Admin + neuer Techniker
        var techs = await admin.GetFromJsonAsync<JsonElement>("/api/v1/technicians");
        Assert.Contains(techs.EnumerateArray(), t => t.GetProperty("id").GetGuid() == techId);

        // Der neue Techniker kann sich anmelden (echtes Login mit gesetztem Passwort).
        var login = await Factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = "techniker-123456" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Nicht_Admin_darf_die_Benutzerverwaltung_nicht_sehen()
    {
        var admin = await RegisterClientAsync();
        var email = $"tech-{Guid.NewGuid():N}@test.de";
        await admin.PostAsJsonAsync("/api/v1/users", NewUser(email));

        // Als Techniker einloggen und die Admin-Endpunkte probieren.
        var techClient = Factory.CreateClient();
        var token = (await (await techClient.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = "techniker-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        techClient.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden, (await techClient.GetAsync("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await techClient.PostAsJsonAsync("/api/v1/users", NewUser($"x-{Guid.NewGuid():N}@test.de"))).StatusCode);
        // /me bleibt für jeden Angemeldeten erreichbar.
        Assert.Equal("technician",
            (await techClient.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("role").GetString());
    }

    [Fact]
    public async Task Doppelte_Email_gibt_409_und_ungueltige_Rolle_422()
    {
        var admin = await RegisterClientAsync();
        var email = $"dup-{Guid.NewGuid():N}@test.de";
        Assert.Equal(HttpStatusCode.Created,
            (await admin.PostAsJsonAsync("/api/v1/users", NewUser(email))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync("/api/v1/users", NewUser(email))).StatusCode);

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PostAsJsonAsync("/api/v1/users",
                NewUser($"r-{Guid.NewGuid():N}@test.de", role: "chef"))).StatusCode);
    }

    [Fact]
    public async Task Update_deaktiviert_Techniker_und_schuetzt_vor_Selbst_Aussperren()
    {
        var admin = await RegisterClientAsync();
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/v1/me");
        var adminId = me.GetProperty("id").GetGuid();

        var email = $"tech-{Guid.NewGuid():N}@test.de";
        var techId = (await (await admin.PostAsJsonAsync("/api/v1/users", NewUser(email)))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Techniker deaktivieren ⇒ verschwindet aus /technicians.
        var upd = await admin.PutAsJsonAsync($"/api/v1/users/{techId}",
            new { displayName = "Max Techniker", role = "technician", isActive = false });
        Assert.Equal(HttpStatusCode.OK, upd.StatusCode);
        var techs = await admin.GetFromJsonAsync<JsonElement>("/api/v1/technicians");
        Assert.DoesNotContain(techs.EnumerateArray(), t => t.GetProperty("id").GetGuid() == techId);

        // Selbst-Aussperr-Schutz: eigene Admin-Rolle entziehen ⇒ 422; sich deaktivieren ⇒ 422.
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PutAsJsonAsync($"/api/v1/users/{adminId}",
                new { displayName = "Chef", role = "office", isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PutAsJsonAsync($"/api/v1/users/{adminId}",
                new { displayName = "Chef", role = "admin", isActive = false })).StatusCode);
    }

    [Fact]
    public async Task Benutzer_sind_mandantenisoliert()
    {
        var orgA = await RegisterClientAsync();
        await orgA.PostAsJsonAsync("/api/v1/users", NewUser($"a-{Guid.NewGuid():N}@test.de"));

        var orgB = await RegisterClientAsync();   // eigener Betrieb
        var usersB = await orgB.GetFromJsonAsync<JsonElement>("/api/v1/users");
        Assert.Equal(1, usersB.GetArrayLength());   // NUR der eigene Admin, nicht der Techniker aus Org A
    }
}
