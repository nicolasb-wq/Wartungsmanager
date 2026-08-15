using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests;

/// <summary>
/// B4 — Maintenance-Adapter gegen echtes PostgreSQL. Referenzsemantik ist der
/// getestete FakePlanAndTaskStore: gleiche Invarianten, jetzt mit DB-Beweis.
/// Die Adapter öffnen ihre Transaktionen SELBST (Tx-Helfer) — die Tests rufen
/// sie deshalb bewusst OHNE äußere Transaktion auf.
/// </summary>
[Collection("pg")]
public sealed class MaintenanceAdapterTests(PostgresFixture fx)
{
    [Fact]
    public async Task InsertTasks_ueberspringt_Konflikte_statt_zu_werfen()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var repo = new MaintenanceTaskEfRepository(ctx, tenant);

        var w1 = DueWindow.ForMonth(2027, 3);
        var w2 = DueWindow.ForMonth(2027, 4);

        Assert.Equal(1, await repo.InsertTasksAsync(g.PlanId, [w1]));
        // w1 existiert ⇒ ux_task_plan_duefrom_open greift ⇒ nur w2 kommt durch:
        Assert.Equal(1, await repo.InsertTasksAsync(g.PlanId, [w1, w2]));

        var open = await repo.GetTasksForPlanAsync(g.PlanId);
        Assert.Equal(2, open.Count);
    }

    [Fact]
    public async Task InsertTasks_stornierte_Aufgabe_blockiert_nicht()
    {
        // Der Index ist PARTIELL (WHERE status <> 'cancelled') — eine stornierte
        // Aufgabe im selben Monat darf die Neuanlage NICHT verhindern.
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var repo = new MaintenanceTaskEfRepository(ctx, tenant);

        var w = DueWindow.ForMonth(2027, 5);
        Assert.Equal(1, await repo.InsertTasksAsync(g.PlanId, [w]));

        var cancelledId = (await repo.GetTasksForPlanAsync(g.PlanId)).Count > 0
            ? await GetSingleTaskId(fx, g.PlanId, w.DueFrom) : Guid.Empty;
        await repo.UpdateStatusAsync(cancelledId, TaskStatus.Cancelled);

        // Kern dieses Tests: der PARTIELLE Index lässt die Neuanlage im selben Monat zu.
        Assert.Equal(1, await repo.InsertTasksAsync(g.PlanId, [w]));
        // Die Abfrage liefert seit der Absage-Regel BEIDE Zeilen (die stornierte und die neue) —
        // ob ein abgesagter Monat als belegt gilt, entscheidet jetzt die Domäne je nach Anlass
        // (CancelledMonths), nicht mehr ein stiller Filter in der Abfrage.
        var alle = await repo.GetTasksForPlanAsync(g.PlanId);
        Assert.Equal(2, alle.Count);
        Assert.Single(alle.Where(t => t.Status == TaskStatus.Cancelled).ToList());
    }

    [Fact]
    public async Task DeleteUnscheduledFuture_loescht_NUR_due_und_zukuenftig()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var repo = new MaintenanceTaskEfRepository(ctx, tenant);

        var reference = new DateOnly(2027, 6, 15);
        await repo.InsertTasksAsync(g.PlanId,
            [DueWindow.ForMonth(2027, 5), DueWindow.ForMonth(2027, 7), DueWindow.ForMonth(2027, 8)]);
        // Juli-Aufgabe terminieren — sie MUSS überleben:
        var julyId = await GetSingleTaskId(fx, g.PlanId, new DateOnly(2027, 7, 1));
        await repo.UpdateStatusAsync(julyId, TaskStatus.Scheduled);

        var deleted = await repo.DeleteUnscheduledFutureTasksAsync(g.PlanId, reference);

        Assert.Equal(1, deleted);   // nur August (due + zukünftig)
        var remaining = await repo.GetTasksForPlanAsync(g.PlanId);
        Assert.Equal(2, remaining.Count);
        Assert.DoesNotContain(remaining, t => t.DueFrom == new DateOnly(2027, 8, 1));
    }

    [Fact]
    public async Task Status_Roundtrip_und_NotFound()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var repo = new MaintenanceTaskEfRepository(ctx, tenant);

        await repo.InsertTasksAsync(g.PlanId, [DueWindow.ForMonth(2027, 9)]);
        var id = await GetSingleTaskId(fx, g.PlanId, new DateOnly(2027, 9, 1));

        var info = await repo.GetStatusAsync(id);
        Assert.NotNull(info);
        Assert.Equal((TaskStatus.Due, g.PlanId), (info.Status, info.PlanId));

        await repo.UpdateStatusAsync(id, TaskStatus.Scheduled);
        Assert.Equal(TaskStatus.Scheduled, (await repo.GetStatusAsync(id))!.Status);

        // TOCTOU-Guard (geguardete Überladung): stimmt der erwartete Alt-Status
        // nicht mehr (paralleler Wechsel), trifft das UPDATE 0 Zeilen ⇒ Konflikt,
        // der Status bleibt unverändert (kein Lost Update).
        await Assert.ThrowsAsync<TaskStatusConflictException>(
            () => repo.UpdateStatusAsync(id, TaskStatus.Due, TaskStatus.Confirmed));   // erwartet Due, ist aber Scheduled
        Assert.Equal(TaskStatus.Scheduled, (await repo.GetStatusAsync(id))!.Status);
        // Mit korrektem Alt-Status greift der Wechsel.
        await repo.UpdateStatusAsync(id, TaskStatus.Scheduled, TaskStatus.Confirmed);
        Assert.Equal(TaskStatus.Confirmed, (await repo.GetStatusAsync(id))!.Status);

        Assert.Null(await repo.GetStatusAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<TaskNotFoundException>(
            () => repo.UpdateStatusAsync(Guid.NewGuid(), TaskStatus.Confirmed));
    }

    [Fact]
    public async Task PlanRepository_Snapshot_und_LastCompletedOn()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var repo = new MaintenancePlanEfRepository(ctx);

        var snap = await repo.GetSnapshotAsync(g.PlanId);
        Assert.NotNull(snap);
        Assert.Equal((12, true, (DateOnly?)null), (snap.IntervalMonths, snap.IsActive, snap.LastCompletedOn));

        await repo.SetLastCompletedOnAsync(g.PlanId, new DateOnly(2027, 2, 20));
        Assert.Equal(new DateOnly(2027, 2, 20), (await repo.GetSnapshotAsync(g.PlanId))!.LastCompletedOn);

        Assert.Null(await repo.GetSnapshotAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<PlanNotFoundException>(
            () => repo.SetLastCompletedOnAsync(Guid.NewGuid(), new DateOnly(2027, 1, 1)));
    }

    [Fact]
    public async Task PersistScheduled_meldet_fehlende_Aufgabe_ohne_die_gueltige_zu_kippen()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var taskRepo = new MaintenanceTaskEfRepository(ctx, tenant);
        var bulk = new BulkSchedulingEfAdapter(ctx);
        var techId = await SeedTechnician(fx, g.OrgId, "tech1@test.de");

        await taskRepo.InsertTasksAsync(g.PlanId, [DueWindow.ForMonth(2027, 10)]);
        var okId = await GetSingleTaskId(fx, g.PlanId, new DateOnly(2027, 10, 1));

        var start = new DateTimeOffset(2027, 10, 5, 8, 0, 0, TimeSpan.Zero);
        var missingId = Guid.NewGuid();   // existiert nicht (z. B. paralleler Plan-Recalc)
        var requests = new[]
        {
            new BulkScheduler.Request(okId, techId, start, start.AddHours(2)),
            new BulkScheduler.Request(missingId, techId, start.AddHours(3), start.AddHours(4)),
        };

        // Per-Aufgabe-Transaktion (Migration 017 verlangt sie fürs Overlap-Netz):
        // die fehlende Aufgabe wird GEMELDET, die gültige trotzdem terminiert —
        // Teilfehler brechen den Batch nicht ab.
        var rejected = await bulk.PersistScheduledAsync(requests);
        Assert.Equal(missingId, Assert.Single(rejected));
        Assert.Equal(TaskStatus.Scheduled, (await taskRepo.GetStatusAsync(okId))!.Status);

        var slots = await bulk.GetSlotsForTechniciansAsync([techId]);
        var slot = Assert.Single(slots);
        Assert.Equal((okId, techId, start), (slot.TaskId, slot.TechnicianId, slot.Start));

        // Fremder Techniker hat keine Slots:
        Assert.Empty(await bulk.GetSlotsForTechniciansAsync([Guid.NewGuid()]));
    }

    // ---- Helfer ----

    internal static async Task<Guid> GetSingleTaskId(PostgresFixture fx, Guid planId, DateOnly dueFrom)
    {
        var raw = await fx.RawScalar(
            "SELECT id FROM maintenance_task WHERE plan_id = @p AND due_from = @d AND status <> 'cancelled'",
            ("p", planId), ("d", dueFrom));
        return Assert.IsType<Guid>(raw);
    }

    internal static async Task<Guid> SeedTechnician(PostgresFixture fx, Guid orgId, string email)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = fx.CreateContext(tenant);
        var user = new Wm.Domain.Identity.AppUser
        {
            Id = Guid.NewGuid(), Email = email, DisplayName = "Techniker T.",
            Role = Wm.Domain.Identity.UserRole.Technician,
        };
        await TestData.InTx(ctx, async () => { ctx.Add(user); await ctx.SaveChangesAsync(); });
        return user.Id;
    }
}
