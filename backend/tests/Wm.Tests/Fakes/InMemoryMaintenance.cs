using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests.Fakes;

public sealed class FixedClock(DateOnly today) : IClock
{
    public DateOnly Today { get; set; } = today;
}

/// <summary>
/// In-Memory-Doppel der Repos. Bildet die DB-INVARIANTEN nach:
///  * InsertTasks respektiert den partiellen Unique-Index (plan_id, due_from)
///    WHERE status &lt;&gt; cancelled — Duplikate übersprungen.
///  * DeleteUnscheduledFuture löscht nur status=due mit due_from &gt; referenceDate.
/// </summary>
public sealed class FakePlanAndTaskStore : IMaintenancePlanRepository, IMaintenanceTaskRepository
{
    private sealed class Row
    {
        public Guid Id = Guid.NewGuid();
        public Guid PlanId;
        public TaskStatus Status;
        public DateOnly DueFrom;
        public DateOnly DueUntil;
    }

    private readonly Dictionary<Guid, PlanSnapshot> _plans = new();
    private readonly List<Row> _tasks = [];

    public FakePlanAndTaskStore AddPlan(PlanSnapshot p) { _plans[p.PlanId] = p; return this; }
    public IReadOnlyList<(Guid PlanId, TaskStatus Status, DateOnly DueFrom)> AllTasks()
        => _tasks.Select(t => (t.PlanId, t.Status, t.DueFrom)).ToList();

    public Guid SeedTaskWithId(Guid planId, TaskStatus status, DateOnly dueFrom)
    {
        var row = new Row { PlanId = planId, Status = status, DueFrom = dueFrom,
            DueUntil = new DateOnly(dueFrom.Year, dueFrom.Month,
                DateTime.DaysInMonth(dueFrom.Year, dueFrom.Month)) };
        _tasks.Add(row);
        return row.Id;
    }

    public Task<PlanSnapshot?> GetSnapshotAsync(Guid planId, CancellationToken ct = default)
        => Task.FromResult(_plans.TryGetValue(planId, out var p) ? p : null);

    public Task SetLastCompletedOnAsync(Guid planId, DateOnly date, CancellationToken ct = default)
    {
        _plans[planId] = _plans[planId] with { LastCompletedOn = date };
        return Task.CompletedTask;
    }

    // Wie der echte Adapter: ALLE Aufgaben, auch abgesagte — ob ihr Monat belegt ist,
    // entscheidet die Domäne je nach Anlass (CancelledMonths).
    public Task<IReadOnlyList<ExistingTask>> GetTasksForPlanAsync(Guid planId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ExistingTask>>(_tasks
            .Where(t => t.PlanId == planId)
            .Select(t => new ExistingTask(t.PlanId, t.DueFrom, t.Status)).ToList());

    public Task<int> InsertTasksAsync(Guid planId, IReadOnlyList<DueWindow> windows, CancellationToken ct = default)
    {
        int inserted = 0;
        foreach (var w in windows)
        {
            bool blocked = _tasks.Any(t => t.PlanId == planId
                && t.DueFrom == w.DueFrom && t.Status != TaskStatus.Cancelled);
            if (blocked) continue;
            _tasks.Add(new Row { PlanId = planId, Status = TaskStatus.Due,
                                 DueFrom = w.DueFrom, DueUntil = w.DueUntil });
            inserted++;
        }
        return Task.FromResult(inserted);
    }

    public Task<int> DeleteUnscheduledFutureTasksAsync(Guid planId, DateOnly referenceDate, CancellationToken ct = default)
    {
        int removed = _tasks.RemoveAll(t => t.PlanId == planId
            && t.Status == TaskStatus.Due && t.DueFrom > referenceDate);
        return Task.FromResult(removed);
    }

    public Task<TaskStatusInfo?> GetStatusAsync(Guid taskId, CancellationToken ct = default)
    {
        var r = _tasks.FirstOrDefault(t => t.Id == taskId);
        return Task.FromResult(r is null ? null
            : new TaskStatusInfo(r.Id, r.PlanId, r.Status, r.DueFrom));
    }

    public Task UpdateStatusAsync(Guid taskId, TaskStatus newStatus, CancellationToken ct = default)
    {
        _tasks.First(t => t.Id == taskId).Status = newStatus;
        return Task.CompletedTask;
    }

    public Task UpdateStatusAsync(Guid taskId, TaskStatus expectedStatus, TaskStatus newStatus,
        CancellationToken ct = default)
    {
        var row = _tasks.First(t => t.Id == taskId);
        if (row.Status != expectedStatus)
            throw new TaskStatusConflictException(taskId);   // TOCTOU-Guard wie im Adapter
        row.Status = newStatus;
        return Task.CompletedTask;
    }
}
