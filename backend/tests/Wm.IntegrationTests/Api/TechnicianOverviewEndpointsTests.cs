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
/// ADR-0051 (④a) — Büro-Sicht „Techniker": GET /technicians/overview liefert je Techniker
/// Auslastung + zugeordnete Kunden + Termine, strikt org-scoped, office-only.
/// </summary>
public sealed class TechnicianOverviewEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task SeedAssignedTask(Guid orgId, Guid techId, string customer, string city,
        TaskStatus status, DateTimeOffset? start)
    {
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = customer, City = city };
        var pr = new Property { Id = Guid.NewGuid(), CustomerId = c.Id, Label = "Obj", City = city };
        var a = new Asset { Id = Guid.NewGuid(), PropertyId = pr.Id, Label = "Gastherme" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = a.Id, IntervalMonths = 12 };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = status, AssignedUserId = techId,
            DueFrom = today, DueUntil = today.AddDays(30),
            ScheduledStart = start, ScheduledEnd = start?.AddHours(2),
        };
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(c, pr, a, plan, task);
            await ctx.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task Overview_zeigt_Auslastung_Kunden_und_Termine_je_Techniker()
    {
        var (client, orgId) = await RegisterAsync();   // Admin ⇒ „office"-Policy erfüllt
        var tech = await MaintenanceAdapterTests.SeedTechnician(fx, orgId, $"t-{Guid.NewGuid():N}@x.de");
        var now = DateTimeOffset.UtcNow;

        await SeedAssignedTask(orgId, tech, "Meier", "Hamburg", TaskStatus.Scheduled, now.AddDays(2));  // kommend
        await SeedAssignedTask(orgId, tech, "Schulz", "Hamburg", TaskStatus.Due, null);                 // offen, kein Termin
        await SeedAssignedTask(orgId, tech, "Alt", "Hamburg", TaskStatus.Completed, now.AddDays(-3));   // vergangen

        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/technicians/overview");
        var t = list.EnumerateArray().Single();
        Assert.Equal("Techniker T.", t.GetProperty("name").GetString());
        Assert.Equal(1, t.GetProperty("upcomingCount").GetInt32());
        Assert.Equal(2, t.GetProperty("openCount").GetInt32());          // scheduled + due
        Assert.Equal(1, t.GetProperty("upcoming").GetArrayLength());
        Assert.Equal(1, t.GetProperty("recentPast").GetArrayLength());
        Assert.Equal("Meier", t.GetProperty("upcoming")[0].GetProperty("customerName").GetString());
        Assert.Equal(15, t.GetProperty("capacityPerWeek").GetInt32());   // C2: org-Standard (kein eigener Wert)
    }

    [Fact]
    public async Task Overview_Kapazitaet_Standard_und_pro_Techniker()   // C2 (ADR-0057)
    {
        var (client, orgId) = await RegisterAsync();

        // Org-Standard auf 20 setzen.
        var put = await client.PutAsJsonAsync("/api/v1/org/settings", new
        {
            externalMailTestMode = true, externalRemindersEnabled = true,
            reminderLeadDaysList = new[] { 7, 2, 1 }, defaultWeeklyCapacity = 20,
        });
        put.EnsureSuccessStatusCode();

        // Techniker A ohne eigenen Wert (⇒ Standard 20); Techniker B mit eigener Kapazität 8.
        var techA = await MaintenanceAdapterTests.SeedTechnician(fx, orgId, $"a-{Guid.NewGuid():N}@x.de");
        var createB = await client.PostAsJsonAsync("/api/v1/users", new
        {
            email = $"b-{Guid.NewGuid():N}@x.de", displayName = "Berta B", role = "technician",
            password = "passwort-123456", weeklyCapacity = 8,
        });
        createB.EnsureSuccessStatusCode();
        var techB = (await createB.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/technicians/overview");
        var capById = list.EnumerateArray().ToDictionary(
            t => t.GetProperty("id").GetGuid(), t => t.GetProperty("capacityPerWeek").GetInt32());
        Assert.Equal(20, capById[techA]);   // Standard greift
        Assert.Equal(8, capById[techB]);    // eigener Wert überschreibt
    }

    [Fact]
    public async Task Kapazitaet_ausserhalb_1_bis_200_ist_422()   // C2 (ADR-0057)
    {
        var (client, _) = await RegisterAsync();
        var r = await client.PostAsJsonAsync("/api/v1/users", new
        {
            email = $"x-{Guid.NewGuid():N}@x.de", displayName = "X", role = "technician",
            password = "passwort-123456", weeklyCapacity = 0,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task Overview_ist_strikt_org_scoped()
    {
        var (clientA, orgA) = await RegisterAsync();
        var (_, orgB) = await RegisterAsync();
        var techB = await MaintenanceAdapterTests.SeedTechnician(fx, orgB, $"b-{Guid.NewGuid():N}@x.de");
        await SeedAssignedTask(orgB, techB, "FremdKunde", "München", TaskStatus.Due, null);

        // Org A hat KEINE Techniker/Aufgaben ⇒ leere Liste (kein Leak aus Org B).
        var list = await clientA.GetFromJsonAsync<JsonElement>("/api/v1/technicians/overview");
        Assert.Equal(0, list.GetArrayLength());
    }

    [Fact]
    public async Task Overview_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.GetAsync("/api/v1/technicians/overview")).StatusCode);
    }
}
