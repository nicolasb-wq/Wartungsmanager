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
        // TOCTOU-Guard: der erwartete Alt-Status wandert in die WHERE-Klausel des
        // UPDATE. Hat ein paralleler Wechsel den Status zwischen Lesen und Schreiben
        // verändert, trifft das UPDATE 0 Zeilen → Konflikt (kein Lost Update, der
        // einen von der Zustandsmaschine verbotenen Endzustand hinterlassen könnte).
        await tasks.UpdateStatusAsync(taskId, info.Status, target, ct);
    }
}

/// <summary>Nebenläufiger Statuswechsel: der erwartete Alt-Status stimmt beim
/// Schreiben nicht mehr (paralleler Wechsel). Controller → 409.</summary>
public sealed class TaskStatusConflictException(Guid id)
    : Exception($"Aufgabe {id} wurde parallel geändert — Statuswechsel abgebrochen.");
