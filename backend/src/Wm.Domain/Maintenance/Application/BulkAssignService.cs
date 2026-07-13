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

        if (toPersist.Count > 0)
            await port.PersistAssignmentsAsync(toPersist, ct);
        return outcomes;
    }
}

public sealed record BulkAssignOutcome(Guid TaskId, bool Success, string? Error);
public sealed record BulkAssignment(Guid TaskId, Guid TechnicianId, TaskStatus NewStatus);

public interface IBulkAssignPort
{
    Task<IReadOnlyDictionary<Guid, TaskStatus>> GetStatusesAsync(
        IReadOnlyList<Guid> taskIds, CancellationToken ct = default);

    /// <summary>Schreibt Techniker + neuen Status aller Erfolge in EINER Transaktion.</summary>
    Task PersistAssignmentsAsync(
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
