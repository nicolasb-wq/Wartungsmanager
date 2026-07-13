using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests;

/// <summary>
/// B4 — ICS-Feed-Adapter (SICHERHEITSKRITISCH): org-übergreifender User-Lookup
/// OHNE Tenant-Kontext via feed_user_lookup-Policy (Migration 010), danach
/// strikt user-/org-gebundene Events.
/// </summary>
[Collection("pg")]
public sealed class IcsFeedAdapterTests(PostgresFixture fx)
{
    private static readonly DateOnly Today = new(2027, 3, 1);

    [Fact]
    public async Task GetFeedUser_findet_User_OHNE_Tenant_Kontext_und_setzt_den_Scope()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var techId = await MaintenanceAdapterTests.SeedTechnician(fx, g.OrgId, "feed-tech@test.de");

        // Frischer Kontext OHNE OrganizationId — exakt die Lage des anonymen Feeds:
        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var adapter = new IcsFeedEfAdapter(ctx, tenant, new TestClock(Today));

        var user = await adapter.GetFeedUserAsync(techId);

        Assert.NotNull(user);
        Assert.Equal(("Techniker T.", 1), (user.DisplayName, user.TokenVersion));
        Assert.Equal(g.OrgId, tenant.OrganizationId);   // Portvertrag: Scope aus Token-User
    }

    [Fact]
    public async Task GetFeedUser_liefert_null_fuer_unbekannt_und_inaktiv()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var techId = await MaintenanceAdapterTests.SeedTechnician(fx, g.OrgId, "inactive@test.de");
        var tenantForDeactivate = new TenantContext { OrganizationId = g.OrgId };
        await using (var setup = fx.CreateContext(tenantForDeactivate))
            await TestData.InTx(setup, async () =>
            {
                var u = await setup.Users.SingleAsync(u => u.Id == techId);
                u.IsActive = false;
                await setup.SaveChangesAsync();
            });

        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var adapter = new IcsFeedEfAdapter(ctx, tenant, new TestClock(Today));

        Assert.Null(await adapter.GetFeedUserAsync(Guid.NewGuid()));   // unbekannt
        Assert.Null(await adapter.GetFeedUserAsync(techId));           // inaktiv
        Assert.Null(tenant.OrganizationId);                            // kein Scope gesetzt
    }

    [Fact]
    public async Task Events_sind_strikt_user_gebunden_und_nur_kommende()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenantSetup = new TenantContext { OrganizationId = g.OrgId };
        var me = await MaintenanceAdapterTests.SeedTechnician(fx, g.OrgId, "ich@test.de");
        var colleague = await MaintenanceAdapterTests.SeedTechnician(fx, g.OrgId, "kollege@test.de");

        var future = new DateTimeOffset(2027, 3, 10, 8, 0, 0, TimeSpan.Zero);
        await SeedScheduledTask(fx, tenantSetup, g.PlanId, 6, me, future, TaskStatus.Scheduled);
        await SeedScheduledTask(fx, tenantSetup, g.PlanId, 7, me,
            new DateTimeOffset(2027, 2, 20, 8, 0, 0, TimeSpan.Zero), TaskStatus.Scheduled);   // Vergangenheit
        await SeedScheduledTask(fx, tenantSetup, g.PlanId, 8, colleague, future.AddDays(1), TaskStatus.Scheduled);
        await SeedScheduledTask(fx, tenantSetup, g.PlanId, 9, me, future.AddDays(2), TaskStatus.Confirmed);

        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var adapter = new IcsFeedEfAdapter(ctx, tenant, new TestClock(Today));
        Assert.NotNull(await adapter.GetFeedUserAsync(me));   // setzt Scope wie im echten Flow

        var events = await adapter.GetUpcomingEventsAsync(me);

        Assert.Equal(2, events.Count);   // 1× scheduled + 1× confirmed, NIE der Kollege, NIE Vergangenheit
        Assert.Equal(future, events[0].StartUtc);
        Assert.Contains("Gastherme Keller", events[0].Summary);
        Assert.Contains("Testkunde GmbH", events[0].Summary);
    }

    [Fact]
    public async Task Feed_Lookup_beschaedigt_nachfolgende_Tenant_Queries_NICHT()
    {
        // Die NULLIF-Absicherung der Policy (Migration 010): Nach einem Feed-Lookup
        // (setzt app.feed_user transaktionslokal) muss eine normale, Tenant-scoped
        // app_user-Query auf derselben (gepoolten) Connection sauber funktionieren —
        // ohne ''::uuid-Cast-Fehler und ohne Fremd-Leak.
        var a = await TestData.SeedOrgGraph(fx);
        var b = await TestData.SeedOrgGraph(fx);
        var techA = await MaintenanceAdapterTests.SeedTechnician(fx, a.OrgId, "a@test.de");
        await MaintenanceAdapterTests.SeedTechnician(fx, b.OrgId, "b@test.de");

        var feedTenant = new TenantContext();
        await using (var feedCtx = fx.CreateContext(feedTenant))
        {
            var adapter = new IcsFeedEfAdapter(feedCtx, feedTenant, new TestClock(Today));
            Assert.NotNull(await adapter.GetFeedUserAsync(techA));
        }

        // Normale Tenant-Query danach — Org B sieht exakt den eigenen User:
        var tenantB = new TenantContext { OrganizationId = b.OrgId };
        await using var ctxB = fx.CreateContext(tenantB);
        var users = await TestData.InTx(ctxB, () => ctxB.Users.ToListAsync());
        var user = Assert.Single(users);
        Assert.Equal("b@test.de", user.Email);
    }

    // ---- Helfer ----

    private static async Task SeedScheduledTask(PostgresFixture fx, TenantContext tenant,
        Guid planId, int month, Guid technicianId, DateTimeOffset start, TaskStatus status)
    {
        await using var ctx = fx.CreateContext(tenant);
        await TestData.InTx(ctx, async () =>
        {
            ctx.Add(new MaintenanceTask
            {
                Id = Guid.NewGuid(), PlanId = planId, Status = status,
                DueFrom = new DateOnly(2027, month, 1), DueUntil = new DateOnly(2027, month, 28),
                AssignedUserId = technicianId,
                ScheduledStart = start, ScheduledEnd = start.AddHours(2),
            });
            await ctx.SaveChangesAsync();
        });
    }
}
