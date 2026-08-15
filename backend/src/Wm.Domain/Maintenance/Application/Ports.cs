namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// Ports (Clean Architecture): Die Application-Schicht spricht NUR gegen diese
/// Interfaces, nie gegen EF/Npgsql. Der Infrastructure-Adapter (mit NuGet-Zugang)
/// implementiert sie über WmDbContext; die Tests über In-Memory-Fakes. Dadurch ist
/// die gesamte Orchestrierungslogik ohne Framework kompilier- und testbar.
///
/// WICHTIG (RLS-Vertrag): Jede Implementierung MUSS innerhalb eines Tenant-Scopes
/// laufen (ITenantContext gesetzt → set_config('app.current_org')). Die Ports
/// führen bewusst KEINE organization_id-Parameter — Mandantentrennung ist Sache
/// der RLS-Schicht, nicht des Application-Codes (kein versehentliches Umgehen).
/// </summary>
public interface IMaintenancePlanRepository
{
    Task<PlanSnapshot?> GetSnapshotAsync(Guid planId, CancellationToken ct = default);
    Task SetLastCompletedOnAsync(Guid planId, DateOnly date, CancellationToken ct = default);
}

public interface IMaintenanceTaskRepository
{
    /// <summary>
    /// ALLE Aufgaben eines Plans — inklusive abgesagter. Der Abgleich, welche Monate als belegt
    /// gelten, ist eine FACHREGEL und gehört in die Domäne (<see cref="CancelledMonths"/>), nicht
    /// in die Abfrage: der automatische Lauf respektiert Absagen, der ausdrückliche Bedien-Anstoß
    /// gibt den Monat wieder frei. Vorher filterte diese Methode stornierte Zeilen weg, wodurch
    /// die Domäne sie gar nicht sehen konnte und der Nachtjob jede Absage überschrieb.
    /// </summary>
    Task<IReadOnlyList<ExistingTask>> GetTasksForPlanAsync(Guid planId, CancellationToken ct = default);

    /// <summary>
    /// Fügt fehlende Aufgaben ein. Rückgabe = tatsächlich eingefügte Anzahl.
    /// Die Implementierung MUSS den DB-Unique-Index ux_task_plan_duefrom_open
    /// respektieren (bei Konflikt: überspringen, nicht werfen) — zweites Idempotenz-Netz.
    /// </summary>
    Task<int> InsertTasksAsync(Guid planId, IReadOnlyList<DueWindow> windows, CancellationToken ct = default);

    /// <summary>
    /// Löscht offene, NOCH NICHT TERMINIERTE Zukunftsaufgaben eines Plans
    /// (Status = due, due_from > referenceDate). Terminierte/laufende bleiben.
    /// Rückgabe = gelöschte Anzahl. Für Planänderung (Regel 6).
    /// </summary>
    Task<int> DeleteUnscheduledFutureTasksAsync(Guid planId, DateOnly referenceDate, CancellationToken ct = default);

    Task<TaskStatusInfo?> GetStatusAsync(Guid taskId, CancellationToken ct = default);
    Task UpdateStatusAsync(Guid taskId, TaskStatus newStatus, CancellationToken ct = default);
    /// <summary>Setzt den Status NUR, wenn er noch <paramref name="expectedStatus"/>
    /// ist (TOCTOU-Guard für nutzergetriebene Wechsel). 0 Zeilen ⇒ paralleler
    /// Wechsel ⇒ TaskStatusConflictException. Die ungeguardete Überladung bleibt
    /// für interne Force-Sets/Tests.</summary>
    Task UpdateStatusAsync(Guid taskId, TaskStatus expectedStatus, TaskStatus newStatus, CancellationToken ct = default);
}

public sealed record TaskStatusInfo(Guid TaskId, Guid PlanId, TaskStatus Status, DateOnly DueFrom);

/// <summary>Testbare, deterministische Zeitquelle (kein DateTime.Now im Domänencode).</summary>
public interface IClock
{
    DateOnly Today { get; }

    /// <summary>Z-5: Aktueller Zeitpunkt (UTC) — gebraucht für den Ablauf des
    /// Verschiebe-Tokens, der auf Sekunden genau ist. Der Standard leitet ihn aus
    /// <see cref="Today"/> ab (Mitternacht), sodass Test-Uhren deterministisch bleiben,
    /// ohne dass jede von ihnen etwas ergänzen muss. Die Produktiv-Uhr überschreibt ihn.</summary>
    DateTimeOffset Now => new(Today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}

/// <summary>
/// AP 5.2: Port für Batch-Terminierung. RLS-Vertrag wie überall (Tenant-Scope).
/// </summary>
public interface IBulkSchedulingPort
{
    /// <summary>Aktuelle Stati der angefragten Aufgaben (fehlende ⇒ nicht im Dictionary).</summary>
    Task<IReadOnlyDictionary<Guid, TaskStatus>> GetStatusesAsync(
        IReadOnlyList<Guid> taskIds, CancellationToken ct = default);

    /// <summary>Bereits belegte Zeitfenster der genannten Techniker (für Konfliktprüfung).</summary>
    Task<IReadOnlyList<ScheduleConflicts.Slot>> GetSlotsForTechniciansAsync(
        IReadOnlyList<Guid> technicianIds, CancellationToken ct = default);

    /// <summary>
    /// Schreibt Terminierung + Statuswechsel (→ scheduled) der Aufgaben — jede in
    /// EIGENER Transaktion, damit eine vom DB-Konfliktnetz (Migration 017:
    /// EXCLUDE gegen Techniker-Überlappung) abgewiesene Buchung die anderen nicht
    /// mitreißt (Teilfehler-Prinzip). Liefert die TaskIds, die die DB wegen einer
    /// gleichzeitigen/kollidierenden Buchung ABGELEHNT hat (leer = alles geschrieben).
    /// </summary>
    Task<IReadOnlyList<Guid>> PersistScheduledAsync(
        IReadOnlyList<BulkScheduler.Request> scheduled, CancellationToken ct = default);
}
