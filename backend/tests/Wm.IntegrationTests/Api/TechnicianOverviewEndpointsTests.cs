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
