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
