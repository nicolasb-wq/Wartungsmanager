using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Persistence;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Adapters;

/// <summary>
/// B6 — EF-Adapter für IBulkAssignPort (Vertrag §5). Persistiert alle Erfolge
/// in EINER Transaktion; verschwindet eine Aufgabe zwischen Statuslesung und
/// Schreiben (0 Zeilen), wird sie still übersprungen (best effort — der Report
/// basiert auf dem gelesenen Status, wie im Mock).
/// </summary>
public sealed class BulkAssignEfAdapter(WmDbContext ctx) : IBulkAssignPort
{
    public Task<IReadOnlyDictionary<Guid, TaskStatus>> GetStatusesAsync(
        IReadOnlyList<Guid> taskIds, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyDictionary<Guid, TaskStatus>>(async () =>
            await ctx.MaintenanceTasks.AsNoTracking()
                .Where(t => taskIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Status, ct), ct);

    public Task PersistAssignmentsAsync(
        IReadOnlyList<BulkAssignment> assignments, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            foreach (var a in assignments)
                await ctx.MaintenanceTasks
                    .Where(t => t.Id == a.TaskId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(t => t.Status, a.NewStatus)
                        .SetProperty(t => t.AssignedUserId, a.TechnicianId), ct);
        }, ct);
}
