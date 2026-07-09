namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// AP 5.2: Batch-Terminierung. Orchestriert den puren BulkScheduler mit Persistenz.
/// Ablauf: (1) aktuelle Stati + belegte Slots über Ports laden, (2) BulkScheduler
/// rechnen lassen (Teilfehler + Intra-Batch-Konflikte, reine Logik), (3) NUR die
/// erfolgreichen Positionen in EINER Transaktion schreiben (Port-Vertrag), (4) den
/// unveränderten Report zurückgeben. Der Controller übersetzt ihn in die Antwort.
/// </summary>
public sealed class BulkSchedulingService(IBulkSchedulingPort port)
{
    public async Task<BulkScheduler.Report> ScheduleAsync(
        IReadOnlyList<BulkScheduler.Request> requests,
        bool overrideConflicts = false,
        CancellationToken ct = default)
    {
        if (requests.Count == 0) return new BulkScheduler.Report([]);

        // Nur die betroffenen Aufgaben + der Techniker-Slotbestand werden geladen
        // (kein Full-Scan): die Ports bekommen die IDs/Techniker aus dem Batch.
        var taskIds = requests.Select(r => r.TaskId).Distinct().ToList();
        var technicianIds = requests.Select(r => r.TechnicianId).Distinct().ToList();

        var statusByTask = await port.GetStatusesAsync(taskIds, ct);
        var existingSlots = await port.GetSlotsForTechniciansAsync(technicianIds, ct);

        var report = BulkScheduler.Apply(requests, statusByTask, existingSlots, overrideConflicts);

        // Nur Erfolge persistieren — in einer Transaktion (Port garantiert Atomarität).
        var toPersist = requests
            .Where(r => report.Items.First(i => i.TaskId == r.TaskId).Success)
            .ToList();
        if (toPersist.Count > 0)
            await port.PersistScheduledAsync(toPersist, ct);

        return report;
    }
}
