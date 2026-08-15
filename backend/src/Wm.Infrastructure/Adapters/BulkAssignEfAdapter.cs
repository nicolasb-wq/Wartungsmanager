using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Persistence;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Adapters;

/// <summary>
/// B6 — EF-Adapter für IBulkAssignPort (Vertrag §5). Persistiert JEDE Zuweisung in einer
/// EIGENEN Transaktion (wie PersistScheduledAsync): so reißt weder eine Doppelbuchung
/// (EXCLUDE-Netz) noch eine zwischenzeitlich verschwundene Aufgabe die übrigen Positionen
/// mit. Beide Fälle kommen als abgelehnte Ids zurück und landen im Report des Büros.
/// </summary>
public sealed class BulkAssignEfAdapter(WmDbContext ctx) : IBulkAssignPort
{
    public Task<IReadOnlyDictionary<Guid, TaskStatus>> GetStatusesAsync(
        IReadOnlyList<Guid> taskIds, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyDictionary<Guid, TaskStatus>>(async () =>
            await ctx.MaintenanceTasks.AsNoTracking()
                .Where(t => taskIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Status, ct), ct);

    public async Task<IReadOnlyList<Guid>> PersistAssignmentsAsync(
        IReadOnlyList<BulkAssignment> assignments, CancellationToken ct = default)
    {
        var abgelehnt = new List<Guid>();
        foreach (var a in assignments)
        {
            try
            {
                // EIGENE Transaktion je Zuweisung — spiegelbildlich zu PersistScheduledAsync.
                // Vorher lief der ganze Stapel in EINER: hängt man eine bereits terminierte
                // Aufgabe auf einen Techniker um, dessen Slot kollidiert, schlug das DB-Netz
                // (EXCLUDE ex_task_technician_no_overlap) zu und riss ALLE anderen Zuweisungen
                // mit — obwohl der Report jede als Erfolg auswies und die Klasse ausdrücklich
                // zusichert, dass Teilfehler den Batch nie abbrechen.
                await ctx.InTxAsync(async () =>
                {
                    var updated = await ctx.MaintenanceTasks
                        .Where(t => t.Id == a.TaskId)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(t => t.Status, a.NewStatus)
                            .SetProperty(t => t.AssignedUserId, a.TechnicianId), ct);
                    if (updated == 0)
                        throw new TaskNotFoundException(a.TaskId);
                }, ct);
            }
            catch (Exception ex) when (PgConflicts.IsTechnicianOverlap(ex))
            {
                abgelehnt.Add(a.TaskId);   // Doppelbuchung — DB-Netz hat gegriffen
            }
            catch (TaskNotFoundException)
            {
                // Aufgabe zwischen Statuslesung und Schreiben verschwunden (z. B. paralleler
                // Plan-Recalc) — als Fehlversuch melden, nicht den Batch kippen.
                abgelehnt.Add(a.TaskId);
            }
        }
        return abgelehnt;
    }
}
