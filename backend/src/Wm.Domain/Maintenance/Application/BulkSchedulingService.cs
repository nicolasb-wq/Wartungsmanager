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

        // Nur Erfolge persistieren. Das DB-Konfliktnetz (Migration 017) ist die
        // letzte Instanz: hat zwischen Lesen und Schreiben ein paralleler Vorgang
        // denselben Techniker-Slot belegt, lehnt die DB die Buchung ab und meldet
        // die betroffene TaskId zurück — diese Position wird dann NACHträglich im
        // Report auf Fehler gedreht (Teilfehler brechen den Batch nicht ab).
        var toPersist = requests
            .Where(r => report.Items.First(i => i.TaskId == r.TaskId).Success)
            .ToList();
        if (toPersist.Count == 0) return report;

        var rejected = await port.PersistScheduledAsync(toPersist, ct);
        if (rejected.Count == 0) return report;

        var rejectedSet = rejected.ToHashSet();
        var amended = report.Items
            .Select(i => rejectedSet.Contains(i.TaskId)
                ? i with { Success = false,
                    Error = "Terminierung fehlgeschlagen (Terminkonflikt beim Techniker oder Aufgabe nicht mehr verfügbar)." }
                : i)
            .ToList();
        return new BulkScheduler.Report(amended);
    }
}
