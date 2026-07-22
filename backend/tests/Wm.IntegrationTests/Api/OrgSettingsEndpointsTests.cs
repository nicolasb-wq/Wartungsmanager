using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>D4 — Org-Versand-Einstellungen: Testmodus-Default AN, Toggle, admin-only.</summary>
public sealed class OrgSettingsEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    [Fact]
    public async Task Neue_Org_startet_im_Testmodus()
    {
        var client = await RegisterClientAsync();
        var s = await client.GetFromJsonAsync<JsonElement>("/api/v1/org/settings");
        // Sicherheits-Default (Migration 001/010): nichts geht an echte Kunden.
        Assert.True(s.GetProperty("externalMailTestMode").GetBoolean());
        Assert.True(s.GetProperty("externalRemindersEnabled").GetBoolean());
        Assert.Equal(14, s.GetProperty("reminderLeadDays").GetInt32());
    }

    [Fact]
    public async Task Scharf_schalten_persistiert_und_kommt_auch_in_me_an()
    {
        var client = await RegisterClientAsync();

        var put = await client.PutAsJsonAsync("/api/v1/org/settings",
            new { externalMailTestMode = false, externalRemindersEnabled = true, reminderLeadDays = 21 });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var body = await put.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("externalMailTestMode").GetBoolean());
        Assert.Equal(21, body.GetProperty("reminderLeadDays").GetInt32());

        // /me spiegelt den neuen Testmodus (das Frontend-Banner hängt daran).
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.False(me.GetProperty("externalMailTestMode").GetBoolean());
    }

    [Fact]
    public async Task Ungueltiger_Vorlauf_gibt_422()
    {
        var client = await RegisterClientAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PutAsJsonAsync("/api/v1/org/settings",
                new { externalMailTestMode = true, externalRemindersEnabled = true, reminderLeadDays = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PutAsJsonAsync("/api/v1/org/settings",
                new { externalMailTestMode = true, externalRemindersEnabled = true, reminderLeadDays = 91 })).StatusCode);
    }

    [Fact]
    public async Task Nur_Admins_duerfen_die_Einstellungen_sehen_und_aendern()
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

        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/v1/org/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PutAsJsonAsync("/api/v1/org/settings",
                new { externalMailTestMode = false, externalRemindersEnabled = true, reminderLeadDays = 14 })).StatusCode);
    }

    [Fact]
    public async Task Einstellungen_sind_mandantenisoliert()
    {
        var orgA = await RegisterClientAsync();
        await orgA.PutAsJsonAsync("/api/v1/org/settings",
            new { externalMailTestMode = false, externalRemindersEnabled = false, reminderLeadDays = 30 });

        var orgB = await RegisterClientAsync();   // eigener Betrieb, unberührt
        var b = await orgB.GetFromJsonAsync<JsonElement>("/api/v1/org/settings");
        Assert.True(b.GetProperty("externalMailTestMode").GetBoolean());       // weiterhin Default
        Assert.True(b.GetProperty("externalRemindersEnabled").GetBoolean());
        Assert.Equal(14, b.GetProperty("reminderLeadDays").GetInt32());
    }
}
