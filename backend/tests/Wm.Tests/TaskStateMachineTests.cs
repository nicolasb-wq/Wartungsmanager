using Wm.Domain.Maintenance;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

public static class TaskStateMachineTests
{
    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Happy Path: due→scheduled→confirmed→in_progress→completed", () =>
        {
            TaskStateMachine.EnsureTransition(TaskStatus.Due, TaskStatus.Scheduled);
            TaskStateMachine.EnsureTransition(TaskStatus.Scheduled, TaskStatus.Confirmed);
            TaskStateMachine.EnsureTransition(TaskStatus.Confirmed, TaskStatus.InProgress);
            TaskStateMachine.EnsureTransition(TaskStatus.InProgress, TaskStatus.Completed);
        }),

        ("completed ist terminal (kein Übergang mehr erlaubt)", () =>
        {
            foreach (TaskStatus to in Enum.GetValues<TaskStatus>())
                Assert.False(TaskStateMachine.CanTransition(TaskStatus.Completed, to),
                    $"completed → {to} darf nicht erlaubt sein");
        }),

        ("cancelled ist terminal", () =>
        {
            foreach (TaskStatus to in Enum.GetValues<TaskStatus>())
                Assert.False(TaskStateMachine.CanTransition(TaskStatus.Cancelled, to));
        }),

        ("due → completed ohne Durchführung ist verboten", () =>
        {
            var ex = Assert.Throws<InvalidTransitionException>(() =>
                TaskStateMachine.EnsureTransition(TaskStatus.Due, TaskStatus.Completed));
            Assert.Equal(TaskStatus.Due, ex.From);
            Assert.Equal(TaskStatus.Completed, ex.To);
        }),

        ("due → in_progress überspringt Terminierung: verboten", () =>
        {
            Assert.False(TaskStateMachine.CanTransition(TaskStatus.Due, TaskStatus.InProgress));
        }),

        ("scheduled → due (Termin zurückziehen) ist erlaubt", () =>
        {
            Assert.True(TaskStateMachine.CanTransition(TaskStatus.Scheduled, TaskStatus.Due));
        }),

        ("in_progress → failed (Fehlschlag vor Ort) ist erlaubt", () =>
        {
            Assert.True(TaskStateMachine.CanTransition(TaskStatus.InProgress, TaskStatus.Failed));
        }),

        ("in_progress → cancelled ist verboten (laufende Arbeit wird abgeschlossen oder scheitert)", () =>
        {
            Assert.False(TaskStateMachine.CanTransition(TaskStatus.InProgress, TaskStatus.Cancelled));
        }),

        ("postponed → scheduled (Neuterminierung) ist erlaubt", () =>
        {
            Assert.True(TaskStateMachine.CanTransition(TaskStatus.Postponed, TaskStatus.Scheduled));
        }),

        ("failed → scheduled (Neuanlauf) ist erlaubt", () =>
        {
            Assert.True(TaskStateMachine.CanTransition(TaskStatus.Failed, TaskStatus.Scheduled));
        }),
    };
}
