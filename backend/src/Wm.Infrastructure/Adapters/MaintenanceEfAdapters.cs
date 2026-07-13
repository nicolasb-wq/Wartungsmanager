using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Adapters;

/// <summary>B4: EF-Adapter für IMaintenancePlanRepository.</summary>
public sealed class MaintenancePlanEfRepository(WmDbContext ctx) : IMaintenancePlanRepository
{
    public Task<PlanSnapshot?> GetSnapshotAsync(Guid planId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var plan = await ctx.MaintenancePlans.AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == planId, ct);
            return plan?.ToSnapshot();
        }, ct);

    public Task SetLastCompletedOnAsync(Guid planId, DateOnly date, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var updated = await ctx.MaintenancePlans
                .Where(p => p.Id == planId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastCompletedOn, date), ct);
            if (updated == 0)
                throw new PlanNotFoundException(planId);
        }, ct);
}

/// <summary>
/// B4: EF-Adapter für IMaintenanceTaskRepository. Vertragspunkte (NEXT.md):
///  * InsertTasks respektiert ux_task_plan_duefrom_open — ON CONFLICT DO NOTHING
///    (überspringen statt werfen), Rückgabe = tatsächlich eingefügte Anzahl.
///  * DeleteUnscheduledFuture löscht NUR status=due UND due_from &gt; referenceDate.
/// Referenzsemantik: FakePlanAndTaskStore (dieselben Invarianten, getestet).
/// </summary>
public sealed class MaintenanceTaskEfRepository(WmDbContext ctx, ITenantContext tenant)
    : IMaintenanceTaskRepository
{
    public Task<IReadOnlyList<ExistingTask>> GetOpenTasksForPlanAsync(
        Guid planId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<ExistingTask>>(async () =>
            await ctx.MaintenanceTasks.AsNoTracking()
                .Where(t => t.PlanId == planId && t.Status != TaskStatus.Cancelled)
                .Select(t => new ExistingTask(t.PlanId, t.DueFrom, t.Status))
                .ToListAsync(ct), ct);

    public Task<int> InsertTasksAsync(
        Guid planId, IReadOnlyList<DueWindow> windows, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Raw SQL statt EF-Add: EF kennt kein ON CONFLICT DO NOTHING, und genau
            // dieses Verhalten ist Portvertrag (zweites Idempotenz-Netz unter dem
            // partiellen Unique-Index). organization_id explizit, weil der
            // SaveChanges-Interceptor bei raw SQL nicht greift.
            var org = tenant.RequiredOrganizationId;
            int inserted = 0;
            foreach (var w in windows)
            {
                inserted += await ctx.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO maintenance_task (organization_id, plan_id, status, due_from, due_until)
                    VALUES ({org}, {planId}, 'due', {w.DueFrom}, {w.DueUntil})
                    ON CONFLICT DO NOTHING
                    """, ct);
            }
            return inserted;
        }, ct);

    public Task<int> DeleteUnscheduledFutureTasksAsync(
        Guid planId, DateOnly referenceDate, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.MaintenanceTasks
            .Where(t => t.PlanId == planId
                        && t.Status == TaskStatus.Due
                        && t.DueFrom > referenceDate)
            .ExecuteDeleteAsync(ct), ct);

    public Task<TaskStatusInfo?> GetStatusAsync(Guid taskId, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.MaintenanceTasks.AsNoTracking()
            .Where(t => t.Id == taskId)
            .Select(t => new TaskStatusInfo(t.Id, t.PlanId, t.Status, t.DueFrom))
            .SingleOrDefaultAsync(ct), ct);

    public Task UpdateStatusAsync(Guid taskId, TaskStatus newStatus, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var updated = await ctx.MaintenanceTasks
                .Where(t => t.Id == taskId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, newStatus), ct);
            if (updated == 0)
                throw new TaskNotFoundException(taskId);
        }, ct);
}

/// <summary>
/// B4: EF-Adapter für IBulkSchedulingPort (AP 5.2). PersistScheduled schreibt
/// ALLE erfolgreichen Terminierungen in EINER Transaktion — verschwindet eine
/// Aufgabe zwischendurch (0 Zeilen betroffen), rollt alles zurück.
/// </summary>
public sealed class BulkSchedulingEfAdapter(WmDbContext ctx) : IBulkSchedulingPort
{
    /// <summary>Stati, die einen Techniker-Zeitslot belegen (aktive Buchungen).</summary>
    private static readonly TaskStatus[] BookedStatuses =
        [TaskStatus.Scheduled, TaskStatus.Confirmed, TaskStatus.InProgress];

    public Task<IReadOnlyDictionary<Guid, TaskStatus>> GetStatusesAsync(
        IReadOnlyList<Guid> taskIds, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyDictionary<Guid, TaskStatus>>(async () =>
            await ctx.MaintenanceTasks.AsNoTracking()
                .Where(t => taskIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Status, ct), ct);

    public Task<IReadOnlyList<ScheduleConflicts.Slot>> GetSlotsForTechniciansAsync(
        IReadOnlyList<Guid> technicianIds, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<ScheduleConflicts.Slot>>(async () =>
            await ctx.MaintenanceTasks.AsNoTracking()
                .Where(t => t.AssignedUserId != null
                            && technicianIds.Contains(t.AssignedUserId.Value)
                            && BookedStatuses.Contains(t.Status)
                            && t.ScheduledStart != null && t.ScheduledEnd != null)
                .Select(t => new ScheduleConflicts.Slot(
                    t.Id, t.AssignedUserId!.Value, t.ScheduledStart!.Value, t.ScheduledEnd!.Value))
                .ToListAsync(ct), ct);

    public Task PersistScheduledAsync(
        IReadOnlyList<BulkScheduler.Request> scheduled, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            foreach (var r in scheduled)
            {
                var updated = await ctx.MaintenanceTasks
                    .Where(t => t.Id == r.TaskId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(t => t.Status, TaskStatus.Scheduled)
                        .SetProperty(t => t.AssignedUserId, r.TechnicianId)
                        .SetProperty(t => t.ScheduledStart, r.Start)
                        .SetProperty(t => t.ScheduledEnd, r.End), ct);
                if (updated == 0)
                    throw new TaskNotFoundException(r.TaskId);   // ⇒ Rollback der GESAMTEN Transaktion
            }
        }, ct);
}
