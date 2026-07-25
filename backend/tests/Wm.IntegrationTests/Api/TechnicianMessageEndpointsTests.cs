using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ADR-0052 (④b) — Büro↔Techniker-Nachrichten (beide Richtungen), optionaler Termin-Bezug,
/// Lese-Quittung + „ungelesen"-Zähler beidseitig, strikt org-scoped, Eingaben validiert.
/// </summary>
public sealed class TechnicianMessageEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<(HttpClient Client, Guid UserId)> CreateTechnicianAsync(HttpClient admin)
    {
        var email = $"tech-{Guid.NewGuid():N}@x.de";
        const string pw = "techpass-123456";
        var created = await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Tech T", role = "technician", password = pw });
        created.EnsureSuccessStatusCode();
        var userId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var client = Factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = pw });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return (client, userId);
    }

    private async Task<HttpClient> CreateOfficeAsync(HttpClient admin)
    {
        var email = $"office-{Guid.NewGuid():N}@x.de";
        const string pw = "officepass-123456";
        var created = await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Office B", role = "office", password = pw });
        created.EnsureSuccessStatusCode();

        var client = Factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = pw });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private static async Task<int> UnreadForMe(HttpClient tech)
        => (await tech.GetFromJsonAsync<JsonElement>("/api/v1/me/messages/unread-count")).GetProperty("count").GetInt32();

    private static async Task<int> OfficeUnread(HttpClient office, Guid techId)
    {
        var list = await office.GetFromJsonAsync<JsonElement>("/api/v1/technicians/overview");
        foreach (var t in list.EnumerateArray())
            if (t.GetProperty("id").GetGuid() == techId) return t.GetProperty("unreadCount").GetInt32();
        return -1;
    }

    [Fact]
    public async Task Verlauf_beide_Richtungen_mit_Lese_Quittung_und_Ungelesen_Zaehler()
    {
        var (office, _) = await RegisterAsync();
        var (tech, techId) = await CreateTechnicianAsync(office);

        // Büro → Techniker.
        var sent = await office.PostAsJsonAsync($"/api/v1/technicians/{techId}/messages",
            new { body = "Rechnung mitnehmen" });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.False((await sent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("fromTechnician").GetBoolean());

        Assert.Equal(1, await UnreadForMe(tech));           // Techniker hat 1 ungelesene
        Assert.Equal(0, await OfficeUnread(office, techId)); // Büro-eigene Nachricht zählt nicht

        // Techniker liest (GET quittiert) und antwortet.
        var thread = await tech.GetFromJsonAsync<JsonElement>("/api/v1/me/messages");
        Assert.Equal(1, thread.GetArrayLength());
        Assert.Equal(0, await UnreadForMe(tech));            // nach dem Lesen 0

        var reply = await tech.PostAsJsonAsync("/api/v1/me/messages", new { body = "Erledigt, Rechnung dabei" });
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.True((await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("fromTechnician").GetBoolean());

        Assert.Equal(1, await OfficeUnread(office, techId)); // Büro sieht: Techniker hat geantwortet
        var full = await office.GetFromJsonAsync<JsonElement>($"/api/v1/technicians/{techId}/messages");
        Assert.Equal(2, full.GetArrayLength());              // GET quittiert die Techniker-Antwort
        Assert.Equal(0, await OfficeUnread(office, techId));
    }

    [Fact]
    public async Task Lesestand_ist_pro_Buero_Nutzer_getrennt()   // C1 (ADR-0056)
    {
        var (officeA, _) = await RegisterAsync();
        var officeB = await CreateOfficeAsync(officeA);           // zweiter Büro-Nutzer, gleiche Org
        var (tech, techId) = await CreateTechnicianAsync(officeA);

        // Techniker meldet sich (tech → Büro).
        var reply = await tech.PostAsJsonAsync("/api/v1/me/messages", new { body = "Bin fertig" });
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);

        // Beide Büro-Nutzer sehen zunächst 1 ungelesene.
        Assert.Equal(1, await OfficeUnread(officeA, techId));
        Assert.Equal(1, await OfficeUnread(officeB, techId));

        // A liest den Verlauf (GET quittiert NUR für A).
        var thread = await officeA.GetFromJsonAsync<JsonElement>($"/api/v1/technicians/{techId}/messages");
        Assert.Equal(1, thread.GetArrayLength());

        Assert.Equal(0, await OfficeUnread(officeA, techId));     // A: gelesen
        Assert.Equal(1, await OfficeUnread(officeB, techId));     // B: WEITERHIN ungelesen (pro Nutzer!)

        // B liest ebenfalls ⇒ auch B nun 0.
        await officeB.GetFromJsonAsync<JsonElement>($"/api/v1/technicians/{techId}/messages");
        Assert.Equal(0, await OfficeUnread(officeB, techId));
    }

    [Fact]
    public async Task Termin_Bezug_wird_gesetzt_unbekannter_abgewiesen_422()
    {
        var (office, orgId) = await RegisterAsync();
        var (_, techId) = await CreateTechnicianAsync(office);
        var taskId = await SeedTask(orgId, "Erika", "Gastherme Süd");

        var ok = await office.PostAsJsonAsync($"/api/v1/technicians/{techId}/messages",
            new { body = "Zu diesem Termin: Ersatzteil mitnehmen", relatedTaskId = taskId });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var dto = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("Gastherme Süd", dto.GetProperty("relatedTaskLabel").GetString());

        var bogus = await office.PostAsJsonAsync($"/api/v1/technicians/{techId}/messages",
            new { body = "x", relatedTaskId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bogus.StatusCode);
    }

    [Fact]
    public async Task Leerer_Text_ist_422()
    {
        var (office, _) = await RegisterAsync();
        var (_, techId) = await CreateTechnicianAsync(office);
        var r = await office.PostAsJsonAsync($"/api/v1/technicians/{techId}/messages", new { body = "   " });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task Fremder_Techniker_einer_anderen_Org_ist_404()
    {
        var (officeA, _) = await RegisterAsync();
        var (officeB, _) = await RegisterAsync();
        var (_, techB) = await CreateTechnicianAsync(officeB);

        // Büro A kennt Techniker B nicht (org-scoped) ⇒ 404, kein Fremd-Post.
        var r = await officeA.PostAsJsonAsync($"/api/v1/technicians/{techB}/messages", new { body = "hallo" });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Me_Messages_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/me/messages")).StatusCode);
    }

    private async Task<Guid> SeedTask(Guid orgId, string customer, string asset)
    {
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = customer };
        var pr = new Property { Id = Guid.NewGuid(), CustomerId = c.Id, Label = "Obj" };
        var a = new Asset { Id = Guid.NewGuid(), PropertyId = pr.Id, Label = asset };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = a.Id, IntervalMonths = 12 };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var task = new MaintenanceTask { Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Due,
            DueFrom = today, DueUntil = today.AddDays(30) };
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () => { ctx.AddRange(c, pr, a, plan, task); await ctx.SaveChangesAsync(); });
        return task.Id;
    }
}
