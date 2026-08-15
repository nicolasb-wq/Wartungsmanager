using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

file sealed class FakeAssignPort : IBulkAssignPort
{
    public Dictionary<Guid, TaskStatus> Statuses = new();
    public List<BulkAssignment> Persisted = [];
    public int PersistCalls;
    /// <summary>Aufgaben, die das DB-Netz beim Schreiben ablehnt (Doppelbuchung/verschwunden).</summary>
    public HashSet<Guid> AbgelehntBeimSchreiben = [];

    public Task<IReadOnlyDictionary<Guid, TaskStatus>> GetStatusesAsync(
        IReadOnlyList<Guid> taskIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<Guid, TaskStatus>>(
            taskIds.Where(Statuses.ContainsKey).ToDictionary(id => id, id => Statuses[id]));

    public Task<IReadOnlyList<Guid>> PersistAssignmentsAsync(
        IReadOnlyList<BulkAssignment> assignments, CancellationToken ct = default)
    {
        PersistCalls++;
        // Wie der echte Adapter: abgelehnte Positionen werden NICHT geschrieben, die
        // übrigen schon (je eigene Transaktion).
        Persisted.AddRange(assignments.Where(a => !AbgelehntBeimSchreiben.Contains(a.TaskId)));
        return Task.FromResult<IReadOnlyList<Guid>>(
            assignments.Select(a => a.TaskId).Where(AbgelehntBeimSchreiben.Contains).ToList());
    }
}

/// <summary>
/// B6 — BulkAssignService-Parität zum Frontend-Mock mockTasks.bulkAssign.
/// Deckt jeden Statusfall ab (ASSIGNABLE + gesperrt) inkl. der exakten
/// deutschen Fehlertexte (Drift zwischen Mock und Backend wäre ein Defekt).
/// </summary>
public static class BulkAssignServiceTests
{
    private static readonly Guid Tech = Guid.NewGuid();

    private static IReadOnlyList<BulkAssignOutcome> Assign(IBulkAssignPort port, params Guid[] ids)
        => new BulkAssignService(port).AssignAsync(ids, Tech).GetAwaiter().GetResult();

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Eine beim Schreiben abgelehnte Zuweisung meldet FEHLER und reißt die übrigen nicht mit", () =>
        {
            // Der Befund: Der Adapter schrieb den ganzen Stapel in EINER Transaktion. Hängt man
            // eine bereits terminierte Aufgabe auf einen Techniker mit kollidierendem Slot um,
            // schlug das DB-Netz (EXCLUDE) zu und verwarf ALLES — der Report meldete trotzdem
            // für jede Position Erfolg. Jetzt: nur die kollidierende Position ist ein Fehler.
            var (ok1, kollidiert, ok2) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var port = new FakeAssignPort
            {
                Statuses = { [ok1] = TaskStatus.Due, [kollidiert] = TaskStatus.Scheduled, [ok2] = TaskStatus.Due },
                AbgelehntBeimSchreiben = { kollidiert },
            };

            var r = Assign(port, ok1, kollidiert, ok2);

            Assert.True(r.Single(o => o.TaskId == ok1).Success);
            Assert.True(r.Single(o => o.TaskId == ok2).Success);
            var fehler = r.Single(o => o.TaskId == kollidiert);
            Assert.False(fehler.Success);
            Assert.True(fehler.Error!.Contains("bereits einen Termin"), fehler.Error);
            // Die gesunden Positionen sind wirklich geschrieben — kein Totalabbruch.
            Assert.Equal(2, port.Persisted.Count);
            Assert.False(port.Persisted.Any(a => a.TaskId == kollidiert));
        }),

        ("due und postponed werden scheduled, scheduled bleibt (Umterminierung)", () =>
        {
            var (due, post, sched) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var port = new FakeAssignPort { Statuses = {
                [due] = TaskStatus.Due, [post] = TaskStatus.Postponed, [sched] = TaskStatus.Scheduled } };

            var r = Assign(port, due, post, sched);

            Assert.True(r.All(x => x.Success));
            Assert.Equal(1, port.PersistCalls);   // EINE Transaktion
            Assert.Equal(TaskStatus.Scheduled, port.Persisted.First(p => p.TaskId == due).NewStatus);
            Assert.Equal(TaskStatus.Scheduled, port.Persisted.First(p => p.TaskId == post).NewStatus);
            Assert.Equal(TaskStatus.Scheduled, port.Persisted.First(p => p.TaskId == sched).NewStatus);
            Assert.True(port.Persisted.All(p => p.TechnicianId == Tech));
        }),

        ("unbekannte Aufgabe ⇒ Teilfehler, bricht den Batch nicht ab", () =>
        {
            var (ok, missing) = (Guid.NewGuid(), Guid.NewGuid());
            var port = new FakeAssignPort { Statuses = { [ok] = TaskStatus.Due } };

            var r = Assign(port, missing, ok);

            Assert.False(r.First(x => x.TaskId == missing).Success);
            Assert.Equal("Aufgabe nicht gefunden.", r.First(x => x.TaskId == missing).Error);
            Assert.True(r.First(x => x.TaskId == ok).Success);
            Assert.Single(port.Persisted);   // nur der Erfolg persistiert
        }),

        ("gesperrte Status liefern den exakten deutschen Fehlertext (Mock-Parität)", () =>
        {
            var cases = new (TaskStatus Status, string Label)[]
            {
                (TaskStatus.Confirmed, "Bestätigt"), (TaskStatus.InProgress, "In Arbeit"),
                (TaskStatus.Completed, "Erledigt"), (TaskStatus.Failed, "Fehlgeschlagen"),
                (TaskStatus.Cancelled, "Storniert"),
            };
            foreach (var (status, label) in cases)
            {
                var id = Guid.NewGuid();
                var port = new FakeAssignPort { Statuses = { [id] = status } };
                var outcome = Assign(port, id)[0];
                Assert.False(outcome.Success);
                Assert.Equal($"Status „{label}“ erlaubt keine Zuweisung.", outcome.Error);
                Assert.Empty(port.Persisted);
            }
        }),

        ("leere Liste ⇒ kein Persist-Aufruf", () =>
        {
            var port = new FakeAssignPort();
            var r = Assign(port);
            Assert.Empty(r);
            Assert.Equal(0, port.PersistCalls);
        }),
    };
}
