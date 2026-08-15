namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// AP 4.1–4.3: Orchestriert die reine TaskGeneration-Funktion mit Persistenz.
/// Framework-frei (nur Ports). Der Hangfire-Recurring-Job (AP 4.3) und der
/// Controller rufen dieselben Methoden — ein Weg, kein Duplikat.
/// </summary>
public sealed class MaintenancePlanService(
    IMaintenancePlanRepository plans,
    IMaintenanceTaskRepository tasks,
    IClock clock)
{
    /// <summary>
    /// Generiert fehlende Aufgaben für EINEN Plan (synchron bei Anlage/Änderung,
    /// AP 4.3 Schritt 3). Idempotent: Doppelaufruf fügt nichts Zusätzliches ein,
    /// weil existierende Aufgaben abgeglichen werden (+ DB-Index als Netz).
    /// </summary>
    /// <param name="cancelled">Wie mit abgesagten Monaten umzugehen ist. Standard
    /// <see cref="CancelledMonths.Respect"/> — der automatische Lauf darf eine Absage des Büros
    /// NICHT überstimmen. Nur der ausdrückliche Bedien-Anstoß übergibt
    /// <see cref="CancelledMonths.Regenerate"/>, um eine versehentliche Absage zu heilen.</param>
    public async Task<int> GenerateForPlanAsync(
        Guid planId, CancelledMonths cancelled = CancelledMonths.Respect, CancellationToken ct = default)
    {
        var snapshot = await plans.GetSnapshotAsync(planId, ct)
            ?? throw new PlanNotFoundException(planId);
        if (!snapshot.IsActive) return 0;

        var existing = await tasks.GetTasksForPlanAsync(planId, ct);
        var missing = TaskGeneration.ComputeMissingTasks(
            snapshot, existing, clock.Today, TaskGeneration.DefaultHorizonMonths, cancelled);
        return missing.Count == 0 ? 0 : await tasks.InsertTasksAsync(planId, missing, ct);
    }

    /// <summary>
    /// AP 4.2 Regel 6 — Planänderung: offene, unterminierte Zukunftsaufgaben löschen
    /// und neu berechnen; terminierte/laufende bleiben unangetastet. Rückgabe:
    /// (gelöscht, neu erzeugt) — der Controller meldet das dem Büro als Hinweis.
    /// </summary>
    public async Task<(int Deleted, int Created)> RecalculateAfterPlanChangeAsync(
        Guid planId, CancellationToken ct = default)
    {
        var snapshot = await plans.GetSnapshotAsync(planId, ct)
            ?? throw new PlanNotFoundException(planId);

        int deleted = await tasks.DeleteUnscheduledFutureTasksAsync(planId, clock.Today, ct);
        if (!snapshot.IsActive) return (deleted, 0);

        // Auch die Neuberechnung nach einer Planänderung ist AUTOMATIK — sie respektiert Absagen.
        var existing = await tasks.GetTasksForPlanAsync(planId, ct);
        var missing = TaskGeneration.ComputeMissingTasks(
            snapshot, existing, clock.Today, TaskGeneration.DefaultHorizonMonths, CancelledMonths.Respect);
        int created = missing.Count == 0 ? 0 : await tasks.InsertTasksAsync(planId, missing, ct);
        return (deleted, created);
    }

    /// <summary>
    /// AP 7.3: Abschluss einer Aufgabe setzt last_completed_on am Plan → der
    /// Folgezyklus rechnet ab dem REALEN Abschlussdatum (TaskGeneration Regel 3a/5).
    /// Wird vom Protokoll-complete-Flow aufgerufen.
    /// </summary>
    public async Task OnTaskCompletedAsync(Guid taskId, CancellationToken ct = default)
    {
        var info = await tasks.GetStatusAsync(taskId, ct)
            ?? throw new TaskNotFoundException(taskId);
        TaskStateMachine.EnsureTransition(info.Status, TaskStatus.Completed);
        await tasks.UpdateStatusAsync(taskId, info.Status, TaskStatus.Completed, ct);   // geguarded (TOCTOU)
        await plans.SetLastCompletedOnAsync(info.PlanId, clock.Today, ct);
    }
}

public sealed class PlanNotFoundException(Guid planId)
    : Exception($"Wartungsplan {planId} nicht gefunden (oder fremde Org — RLS).");

public sealed class TaskNotFoundException(Guid taskId)
    : Exception($"Wartungsaufgabe {taskId} nicht gefunden (oder fremde Org — RLS).");
