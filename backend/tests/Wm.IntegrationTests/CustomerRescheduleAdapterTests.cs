using Microsoft.EntityFrameworkCore;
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
}
