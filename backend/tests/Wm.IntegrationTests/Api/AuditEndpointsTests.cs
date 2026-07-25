using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>Aktivitätsprotokoll (Migration 018): Aktionen erzeugen Einträge, nur
/// Admins lesen, Mandantenisolation.</summary>
public sealed class AuditEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static JsonElement Items(JsonElement page) => page.GetProperty("items");

    [Fact]
    public async Task Scharfschalten_erzeugt_einen_nachvollziehbaren_Eintrag()
    {
        var client = await RegisterClientAsync();
        var put = await client.PutAsJsonAsync("/api/v1/org/settings",
            new { externalMailTestMode = false, externalRemindersEnabled = true, reminderLeadDaysList = new[] { 7, 2, 1 }, defaultWeeklyCapacity = 15 });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/v1/audit");
        Assert.True(Items(page).GetArrayLength() >= 1);
        var entry = Items(page)[0];   // neueste zuerst
        Assert.Equal("org.settings_changed", entry.GetProperty("action").GetString());
        Assert.Contains("Testmodus DEAKTIVIERT", entry.GetProperty("summary").GetString());
        // Actor wurde per Join auf app_user aufgelöst (der registrierende Admin).
        Assert.False(string.IsNullOrEmpty(entry.GetProperty("actorName").GetString()));
    }

    [Fact]
    public async Task Benutzer_anlegen_und_aendern_werden_protokolliert()
    {
        var admin = await RegisterClientAsync();
        var email = $"tech-{Guid.NewGuid():N}@test.de";
        var created = await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Max Techniker", role = "technician", password = "techniker-123456" });
        var techId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await admin.PutAsJsonAsync($"/api/v1/users/{techId}",
            new { displayName = "Max Techniker", role = "office", isActive = true });

        var page = await admin.GetFromJsonAsync<JsonElement>("/api/v1/audit");
        var actions = Items(page).EnumerateArray().Select(e => e.GetProperty("action").GetString()).ToList();
        Assert.Contains("user.created", actions);
        Assert.Contains("user.updated", actions);
    }

    [Fact]
    public async Task Nur_Admins_duerfen_das_Protokoll_lesen()
    {
        var admin = await RegisterClientAsync();
        var email = $"tech-{Guid.NewGuid():N}@test.de";
        await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Techniker", role = "technician", password = "techniker-123456" });

        var tech = Factory.CreateClient();
        var token = (await (await tech.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = "techniker-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        tech.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/v1/audit")).StatusCode);
    }

    [Fact]
    public async Task Protokoll_ist_mandantenisoliert()
    {
        var orgA = await RegisterClientAsync();
        await orgA.PutAsJsonAsync("/api/v1/org/settings",
            new { externalMailTestMode = false, externalRemindersEnabled = true, reminderLeadDaysList = new[] { 7, 2, 1 }, defaultWeeklyCapacity = 15 });

        var orgB = await RegisterClientAsync();   // eigener Betrieb, hat nichts getan
        var page = await orgB.GetFromJsonAsync<JsonElement>("/api/v1/audit");
        Assert.Equal(0, page.GetProperty("total").GetInt32());   // sieht NICHT den Eintrag von Org A
    }
}
