namespace Wm.Domain.Maintenance;

/// <summary>Status einer Wartungsaufgabe (AP 5.1). Werte = DB-CHECK-Constraint in 004_maintenance.sql.</summary>
public enum TaskStatus
{
    Due,
    Scheduled,
    Confirmed,
    InProgress,
    Completed,
    Postponed,
    Failed,
    Cancelled,
}

/// <summary>
/// Unveränderlicher Ausschnitt eines Wartungsplans — genau die Felder,
/// die die Generierungslogik braucht. Keine EF-/DB-Abhängigkeit.
/// </summary>
public sealed record PlanSnapshot(
    Guid PlanId,
    int IntervalMonths,
    int? PreferredMonth,          // 1–12 oder null
    bool IsActive,
    DateOnly? LastCompletedOn,
    DateOnly CreatedOn);

/// <summary>Existierende Aufgabe (nur die für Idempotenz relevanten Felder).</summary>
public sealed record ExistingTask(Guid PlanId, DateOnly DueFrom, TaskStatus Status);

/// <summary>Fälligkeitsfenster = Kalendermonat (Regel 2).</summary>
public sealed record DueWindow(DateOnly DueFrom, DateOnly DueUntil)
{
    public static DueWindow ForMonth(int year, int month)
    {
        var from = new DateOnly(year, month, 1);
        return new DueWindow(from, new DateOnly(year, month, DateTime.DaysInMonth(year, month)));
    }
}
