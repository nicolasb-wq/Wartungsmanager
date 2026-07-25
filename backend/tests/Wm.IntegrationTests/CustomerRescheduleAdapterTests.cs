using Microsoft.EntityFrameworkCore;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests;

/// <summary>
/// ADR-0049 — Reschedule-Adapter DIREKT (ohne HTTP), analog IcsFeedAdapterTests: isoliert,
/// ob der org-übergreifende Task-Lookup OHNE Tenant-Kontext (reschedule_task_lookup-Policy)
/// die Anzeigedaten strikt der Org liefert und den Wunschtermin schreibt.
/// </summary>
[Collection("pg")]
public sealed class CustomerRescheduleAdapterTests(PostgresFixture fx)
{
    private static async Task<Guid> SeedDueTask(PostgresFixture fx, OrgGraph g,
        DateOnly dueFrom, DateOnly dueUntil)
    {
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var taskId = Guid.NewGuid();
        await TestData.InTx(ctx, async () =>
        {
            ctx.Add(new MaintenanceTask
            {
                Id = taskId, PlanId = g.PlanId, Status = TaskStatus.Due,
                DueFrom = dueFrom, DueUntil = dueUntil,
            });
            await ctx.SaveChangesAsync();
        });
        return taskId;
    }

    [Fact]
    public async Task GetView_findet_die_Aufgabe_OHNE_Tenant_Kontext_und_setzt_den_Scope()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var from = new DateOnly(2027, 3, 3);
        var until = new DateOnly(2027, 3, 28);
        var taskId = await SeedDueTask(fx, g, from, until);

        // Frischer Kontext OHNE OrganizationId — exakt die Lage des login-losen Endpoints.
        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var adapter = new CustomerRescheduleEfAdapter(ctx, tenant);

        var view = await adapter.GetViewAsync(taskId);

        Assert.NotNull(view);
        Assert.Equal("Testkunde GmbH", view.CustomerName);
        Assert.Equal("Gastherme Keller", view.AssetLabel);
        Assert.Equal("Testbetrieb SHK", view.OrgName);
        Assert.Equal(TaskStatus.Due, view.Status);
        Assert.Equal(g.OrgId, tenant.OrganizationId);   // Scope aus der gefundenen Org
    }

    [Fact]
    public async Task SetRequestedDate_schreibt_den_Wunsch_und_View_zeigt_ihn()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var from = new DateOnly(2027, 4, 5);
        var until = new DateOnly(2027, 4, 30);
        var taskId = await SeedDueTask(fx, g, from, until);
        var wunsch = new DateOnly(2027, 4, 12);

        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var adapter = new CustomerRescheduleEfAdapter(ctx, tenant);

        Assert.True(await adapter.SetRequestedDateAsync(taskId, wunsch));

        // Roh in der DB (Superuser, RLS-Bypass) — beweist die Persistenz.
        var stored = await fx.RawScalar(
            "SELECT customer_requested_date FROM maintenance_task WHERE id = @p", ("p", taskId));
        Assert.Equal(wunsch, (DateOnly)stored!);

        // Zweiter Kontext (frisch, ohne Org) — View zeigt den Wunsch.
        var t2 = new TenantContext();
        await using var ctx2 = fx.CreateContext(t2);
        var view = await new CustomerRescheduleEfAdapter(ctx2, t2).GetViewAsync(taskId);
        Assert.Equal(wunsch, view!.AlreadyRequestedDate);
    }

    [Fact]
    public async Task GetView_liefert_null_fuer_unbekannte_Aufgabe()
    {
        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var adapter = new CustomerRescheduleEfAdapter(ctx, tenant);

        Assert.Null(await adapter.GetViewAsync(Guid.NewGuid()));
        Assert.Null(tenant.OrganizationId);   // kein Scope gesetzt
    }

    // ---- ADR-0050 (③): Nähe-Tage per PLZ-Region ----

    /// <summary>Legt in der Org einen terminierten Termin (PLZ + Tag) an — Nähe-Kandidat.</summary>
    private static async Task SeedScheduled(PostgresFixture fx, Guid orgId, string plz, DateOnly day,
        TaskStatus status = TaskStatus.Scheduled)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = fx.CreateContext(tenant);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "N" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "O", PostalCode = plz };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "A" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var start = new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, new MaintenanceTask
            {
                // AssignedUserId bewusst null: die Nähe-Query filtert auf Status/Zeit/PLZ,
                // nicht auf den Techniker (spart einen FK-pflichtigen app_user-Seed).
                Id = Guid.NewGuid(), PlanId = plan.Id, Status = status,
                DueFrom = day.AddDays(-3), DueUntil = day.AddDays(10),
                ScheduledStart = start, ScheduledEnd = start.AddHours(2),
            });
            await ctx.SaveChangesAsync();
        });
    }

    /// <summary>Due-Aufgabe MIT PLZ am Objekt (nötig, damit eine Nähe-Region existiert).</summary>
    private static async Task<Guid> SeedDueWithPlz(PostgresFixture fx, Guid orgId, string plz,
        DateOnly dueFrom, DateOnly dueUntil)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = fx.CreateContext(tenant);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Kunde" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "O", PostalCode = plz };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "A" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var taskId = Guid.NewGuid();
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, new MaintenanceTask
            {
                Id = taskId, PlanId = plan.Id, Status = TaskStatus.Due, DueFrom = dueFrom, DueUntil = dueUntil,
            });
            await ctx.SaveChangesAsync();
        });
        return taskId;
    }

    [Fact]
    public async Task NearbyDays_nur_gleiche_Region_im_Fenster_terminiert_ohne_Duplikate()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var from = new DateOnly(2027, 5, 3);
        var to = new DateOnly(2027, 5, 28);
        var taskId = await SeedDueWithPlz(fx, g.OrgId, "20095", from, to);

        var near = new DateOnly(2027, 5, 10);
        await SeedScheduled(fx, g.OrgId, "20144", near);              // gleiche Region, im Fenster ✓
        await SeedScheduled(fx, g.OrgId, "20537", near);              // gleiche Region, SELBER Tag ⇒ Duplikat weg
        await SeedScheduled(fx, g.OrgId, "20099", new DateOnly(2027, 5, 17)); // gleiche Region, anderer Tag ✓
        await SeedScheduled(fx, g.OrgId, "80331", new DateOnly(2027, 5, 12)); // andere Region ✗
        await SeedScheduled(fx, g.OrgId, "20001", new DateOnly(2027, 6, 15)); // Region ok, aber NACH Fenster ✗
        await SeedScheduled(fx, g.OrgId, "20002", near, TaskStatus.Cancelled); // Region/Tag ok, aber storniert ✗

        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var days = await new CustomerRescheduleEfAdapter(ctx, tenant).GetNearbyDaysAsync(taskId, from, to, 6);

        Assert.Equal(new[] { near, new DateOnly(2027, 5, 17) }, days);   // sortiert, dedupliziert, gefiltert
    }

    [Fact]
    public async Task NearbyDays_bevorzugt_engere_3stellige_Region_C3()   // C3 (ADR-0058)
    {
        var g = await TestData.SeedOrgGraph(fx);
        var from = new DateOnly(2027, 7, 1);
        var to = new DateOnly(2027, 7, 31);
        var taskId = await SeedDueWithPlz(fx, g.OrgId, "20095", from, to);   // eigene engere Region „200"

        var frueh = new DateOnly(2027, 7, 5);
        var spaet = new DateOnly(2027, 7, 20);
        await SeedScheduled(fx, g.OrgId, "20537", frueh);   // nur 2-stellig nah („205"), aber FRÜHER
        await SeedScheduled(fx, g.OrgId, "20099", spaet);   // 3-stellig nah („200"), aber SPÄTER

        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var adapter = new CustomerRescheduleEfAdapter(ctx, tenant);

        // max=1: der 3-stellig-nahe (spätere) Tag gewinnt gegen den nur 2-stellig-nahen früheren.
        Assert.Equal(new[] { spaet }, await adapter.GetNearbyDaysAsync(taskId, from, to, 1));
        // Bei genug Platz erscheinen beide, chronologisch angezeigt.
        Assert.Equal(new[] { frueh, spaet }, await adapter.GetNearbyDaysAsync(taskId, from, to, 6));
    }

    [Fact]
    public async Task NearbyDays_leer_wenn_Aufgabe_keine_PLZ_hat()
    {
        var g = await TestData.SeedOrgGraph(fx);   // Objekt „Hauptgebäude" OHNE PLZ
        var from = new DateOnly(2027, 5, 3);
        var to = new DateOnly(2027, 5, 28);
        var taskId = await SeedDueWithPlz(fx, g.OrgId, "", from, to);
        await SeedScheduled(fx, g.OrgId, "20144", new DateOnly(2027, 5, 10));

        var tenant = new TenantContext();
        await using var ctx = fx.CreateContext(tenant);
        var days = await new CustomerRescheduleEfAdapter(ctx, tenant).GetNearbyDaysAsync(taskId, from, to, 6);

        Assert.Empty(days);   // ohne PLZ keine Nähe-Aussage
    }
}
