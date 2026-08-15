using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// B6 (Vertrag §5) — grobe Büro-Disposition: weist mehreren Aufgaben EINEN
/// Techniker zu, OHNE Zeit-Slot. Spiegelt 1:1 den Frontend-Mock
/// `mockTasks.bulkAssign` (die Referenz): dieselbe ASSIGNABLE-Menge
/// {due, postponed, scheduled}, dieselbe Statusfolge (due/postponed → scheduled,
/// scheduled bleibt = Umterminierung), dieselben deutschen Fehlertexte.
/// Teilfehler brechen den Batch NIE ab; die Erfolge persistiert der Port in
/// EINER Transaktion.
/// </summary>
public sealed class BulkAssignService(IBulkAssignPort port)
{
    private static readonly TaskStatus[] Assignable =
        [TaskStatus.Due, TaskStatus.Postponed, TaskStatus.Scheduled];

    public async Task<IReadOnlyList<BulkAssignOutcome>> AssignAsync(
        IReadOnlyList<Guid> taskIds, Guid technicianId, CancellationToken ct = default)
    {
        var statuses = await port.GetStatusesAsync(taskIds, ct);
        var outcomes = new List<BulkAssignOutcome>(taskIds.Count);
        var toPersist = new List<BulkAssignment>();

        foreach (var id in taskIds)
        {
            if (!statuses.TryGetValue(id, out var status))
            {
                outcomes.Add(new(id, false, "Aufgabe nicht gefunden."));
                continue;
            }
            if (Array.IndexOf(Assignable, status) < 0)
            {
                // Deutsche Anführungszeichen „…" wie im Mock (U+201E / U+201C).
                outcomes.Add(new(id, false,
                    $"Status „{TaskStatusLabels.De[status]}“ erlaubt keine Zuweisung."));
                continue;
            }
            // due/postponed → scheduled; ein bereits scheduled-Task wird nur
            // umterminiert (Techniker-Update, kein Statusübergang).
            var newStatus = status is TaskStatus.Due or TaskStatus.Postponed
                ? TaskStatus.Scheduled : status;
            toPersist.Add(new(id, technicianId, newStatus));
            outcomes.Add(new(id, true, null));
        }

        if (toPersist.Count == 0)
            return outcomes;

        // Das DB-Netz (EXCLUDE ex_task_technician_no_overlap) entscheidet erst beim
        // SCHREIBEN — eine bereits terminierte Aufgabe, die auf einen Techniker mit
        // kollidierendem Slot umgehängt wird, fliegt hier raus. Der Report MUSS das
        // sagen: vorher meldete er Erfolg, obwohl die Transaktion alles verworfen hatte.
        var abgelehnt = await port.PersistAssignmentsAsync(toPersist, ct);
        if (abgelehnt.Count == 0)
            return outcomes;

        var abgelehntSet = abgelehnt.ToHashSet();
        for (int i = 0; i < outcomes.Count; i++)
            if (outcomes[i].Success && abgelehntSet.Contains(outcomes[i].TaskId))
                outcomes[i] = outcomes[i] with
                {
                    Success = false,
                    Error = "Konnte nicht zugewiesen werden — der Techniker hat zu dieser Zeit "
                        + "bereits einen Termin (oder die Aufgabe ist zwischenzeitlich entfallen).",
                };
        return outcomes;
    }
}

public sealed record BulkAssignOutcome(Guid TaskId, bool Success, string? Error);
public sealed record BulkAssignment(Guid TaskId, Guid TechnicianId, TaskStatus NewStatus);

public interface IBulkAssignPort
{
    Task<IReadOnlyDictionary<Guid, TaskStatus>> GetStatusesAsync(
        IReadOnlyList<Guid> taskIds, CancellationToken ct = default);

    /// <summary>
    /// Schreibt Techniker + neuen Status. JEDE Zuweisung einzeln, damit eine abgelehnte
    /// (Doppelbuchung über das DB-Netz, zwischenzeitlich verschwundene Aufgabe) die übrigen
    /// NICHT mitreißt — das ist die Zusicherung „Teilfehler brechen den Batch nie ab".
    /// Rückgabe: die Ids, die NICHT geschrieben werden konnten.
    /// </summary>
    Task<IReadOnlyList<Guid>> PersistAssignmentsAsync(
        IReadOnlyList<BulkAssignment> assignments, CancellationToken ct = default);
}

/// <summary>
/// Deutsche Status-Bezeichnungen für Endnutzer-Meldungen — spiegelt das
/// Frontend `statusLabel` (ampel.ts). Fachliche Terminologie, daher in der Domäne.
/// </summary>
public static class TaskStatusLabels
{
    public static readonly IReadOnlyDictionary<TaskStatus, string> De =
        new Dictionary<TaskStatus, string>
        {
            [TaskStatus.Due] = "Fällig",
            [TaskStatus.Scheduled] = "Terminiert",
            [TaskStatus.Confirmed] = "Bestätigt",
            [TaskStatus.InProgress] = "In Arbeit",
            [TaskStatus.Completed] = "Erledigt",
            [TaskStatus.Postponed] = "Verschoben",
            [TaskStatus.Failed] = "Fehlgeschlagen",
            [TaskStatus.Cancelled] = "Storniert",
        };
}
