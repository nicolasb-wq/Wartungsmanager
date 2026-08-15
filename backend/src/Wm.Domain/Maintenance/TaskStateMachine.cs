namespace Wm.Domain.Maintenance;

/// <summary>
/// AP 5.1: Erlaubte Statusübergänge als explizite Zustandsmaschine.
/// Ungültiger Übergang ⇒ der API-Layer antwortet 409 mit sprechender Meldung.
/// Fluss laut Plan: due → scheduled → confirmed → in_progress
///                  → completed | postponed | failed | cancelled
/// </summary>
public static class TaskStateMachine
{
    private static readonly IReadOnlyDictionary<TaskStatus, TaskStatus[]> Allowed =
        new Dictionary<TaskStatus, TaskStatus[]>
        {
            [TaskStatus.Due] = [TaskStatus.Scheduled, TaskStatus.Postponed, TaskStatus.Cancelled],
            [TaskStatus.Scheduled] = [TaskStatus.Confirmed, TaskStatus.InProgress, TaskStatus.Due,
                                      TaskStatus.Postponed, TaskStatus.Cancelled],
            [TaskStatus.Confirmed] = [TaskStatus.InProgress, TaskStatus.Postponed,
                                      TaskStatus.Failed, TaskStatus.Cancelled],
            [TaskStatus.InProgress] = [TaskStatus.Completed, TaskStatus.Failed],
            [TaskStatus.Postponed] = [TaskStatus.Scheduled, TaskStatus.Cancelled],
            // Terminal:
            [TaskStatus.Completed] = [],
            [TaskStatus.Failed] = [TaskStatus.Scheduled, TaskStatus.Cancelled], // Neuanlauf nach Fehlschlag
            [TaskStatus.Cancelled] = [],
        };

    /// <summary>
    /// Aus DIESEN Zuständen darf ein Protokollabschluss die Aufgabe auf „erledigt" setzen.
    ///
    /// Bewusst inklusive <see cref="TaskStatus.Due"/>: der spontane Fällig-Einsatz ohne
    /// vorherige Terminierung ist ein dokumentierter Arbeitsablauf (ProtocolRepository.StartAsync
    /// lässt den Status dann unverändert) — eine starre Prüfung gegen <see cref="Allowed"/>
    /// (Completed nur aus InProgress) würde genau diesen echten Feldfall abwürgen.
    ///
    /// Ausgeschlossen sind die terminalen Zustände (completed/cancelled/failed) und der
    /// geparkte (postponed): Eine abgesagte oder bereits erledigte Wartung darf über den
    /// Protokollweg NICHT nachträglich zu „erledigt" werden — das verschöbe über
    /// plan.last_completed_on den gesamten Folgezyklus der Anlage. Verschobenes wird erst
    /// wieder terminiert (postponed → scheduled), dann gearbeitet.
    /// </summary>
    public static readonly TaskStatus[] CompletableByProtocol =
        [TaskStatus.Due, TaskStatus.Scheduled, TaskStatus.Confirmed, TaskStatus.InProgress];

    /// <summary>Darf für diese Aufgabe ein Protokoll begonnen/abgeschlossen werden?</summary>
    public static bool CanCompleteByProtocol(TaskStatus from)
        => Array.IndexOf(CompletableByProtocol, from) >= 0;

    public static bool CanTransition(TaskStatus from, TaskStatus to)
        => Allowed.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;

    /// <summary>Wirft <see cref="InvalidTransitionException"/> bei verbotenem Übergang.</summary>
    public static void EnsureTransition(TaskStatus from, TaskStatus to)
    {
        if (!CanTransition(from, to))
            throw new InvalidTransitionException(from, to);
    }
}

public sealed class InvalidTransitionException(TaskStatus from, TaskStatus to)
    : InvalidOperationException($"Statusübergang {from} → {to} ist nicht erlaubt.")
{
    public TaskStatus From { get; } = from;
    public TaskStatus To { get; } = to;
}
