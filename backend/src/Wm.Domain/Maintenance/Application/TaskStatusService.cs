namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// AP 5.1: dünne Anwendungslogik über der Zustandsmaschine. Trennt "ist der
/// Übergang erlaubt?" (Domäne) von "persistiere ihn" (Port). Verbotener Übergang
/// ⇒ InvalidTransitionException, die der Controller als 409 mit sprechender
/// Meldung übersetzt (die Meldung trägt die Zustandsmaschine bereits).
/// </summary>
public sealed class TaskStatusService(IMaintenanceTaskRepository tasks)
{
    public async Task ChangeStatusAsync(Guid taskId, TaskStatus target, CancellationToken ct = default)
    {
        var info = await tasks.GetStatusAsync(taskId, ct)
            ?? throw new TaskNotFoundException(taskId);
        TaskStateMachine.EnsureTransition(info.Status, target);   // wirft bei verboten
        await tasks.UpdateStatusAsync(taskId, target, ct);
    }
}
