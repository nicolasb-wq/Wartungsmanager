using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

file sealed class FakeBulkPort : IBulkSchedulingPort
{
    public Dictionary<Guid, TaskStatus> Statuses = new();
    public List<ScheduleConflicts.Slot> Slots = [];
    public List<BulkScheduler.Request> Persisted = [];
    public int PersistCallCount;

    public Task<IReadOnlyDictionary<Guid, TaskStatus>> GetStatusesAsync(
        IReadOnlyList<Guid> taskIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<Guid, TaskStatus>>(
            taskIds.Where(Statuses.ContainsKey).ToDictionary(id => id, id => Statuses[id]));

    public Task<IReadOnlyList<ScheduleConflicts.Slot>> GetSlotsForTechniciansAsync(
        IReadOnlyList<Guid> technicianIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ScheduleConflicts.Slot>>(
            Slots.Where(s => technicianIds.Contains(s.TechnicianId)).ToList());

    /// <summary>TaskIds, die der Fake als DB-abgelehnt simulieren soll (Race/Overlap).</summary>
    public HashSet<Guid> RejectOnPersist = [];

    public Task<IReadOnlyList<Guid>> PersistScheduledAsync(
        IReadOnlyList<BulkScheduler.Request> scheduled, CancellationToken ct = default)
    {
        PersistCallCount++;
        var rejected = scheduled.Where(r => RejectOnPersist.Contains(r.TaskId)).Select(r => r.TaskId).ToList();
        Persisted.AddRange(scheduled.Where(r => !RejectOnPersist.Contains(r.TaskId)));
        return Task.FromResult<IReadOnlyList<Guid>>(rejected);
    }
}

public static class BulkSchedulingServiceTests
{
    private static readonly Guid Tech = Guid.NewGuid();
    private static DateTimeOffset T(int h) => new(2026, 8, 3, h, 0, 0, TimeSpan.FromHours(2));
    private static BulkScheduler.Request Req(Guid task, int von, int bis, Guid? tech = null)
        => new(task, tech ?? Tech, T(von), T(bis));

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Erfolge werden persistiert, Report unverändert durchgereicht", () =>
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            var port = new FakeBulkPort
            { Statuses = { [a] = TaskStatus.Due, [b] = TaskStatus.Postponed } };
            var report = new BulkSchedulingService(port)
                .ScheduleAsync([Req(a, 8, 9), Req(b, 9, 10)]).GetAwaiter().GetResult();
            Assert.Equal(2, report.SucceededCount);
            Assert.Equal(2, port.Persisted.Count);
        }),

        ("NUR Erfolge werden geschrieben — gescheiterte Position NICHT persistiert", () =>
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            var port = new FakeBulkPort
            { Statuses = { [a] = TaskStatus.Due, [b] = TaskStatus.Completed } };  // b: ungültiger Status
            var report = new BulkSchedulingService(port)
                .ScheduleAsync([Req(a, 8, 9), Req(b, 9, 10)]).GetAwaiter().GetResult();
            Assert.Equal(1, report.SucceededCount);
            Assert.Single(port.Persisted);
            Assert.Equal(a, port.Persisted[0].TaskId);
        }),

        ("Kein Erfolg ⇒ Persist wird gar nicht aufgerufen (keine leere Transaktion)", () =>
        {
            var a = Guid.NewGuid();
            var port = new FakeBulkPort { Statuses = { [a] = TaskStatus.Cancelled } };
            var report = new BulkSchedulingService(port)
                .ScheduleAsync([Req(a, 8, 9)]).GetAwaiter().GetResult();
            Assert.Equal(0, report.SucceededCount);
            Assert.Equal(0, port.PersistCallCount);
        }),

        ("Leerer Batch ⇒ leerer Report, kein Port-Zugriff", () =>
        {
            var port = new FakeBulkPort();
            var report = new BulkSchedulingService(port).ScheduleAsync([]).GetAwaiter().GetResult();
            Assert.Empty(report.Items);
            Assert.Equal(0, port.PersistCallCount);
        }),

        ("Konflikt mit Bestand blockiert ohne Override — mit Override wird persistiert", () =>
        {
            var a = Guid.NewGuid();
            var bestand = new ScheduleConflicts.Slot(Guid.NewGuid(), Tech, T(8), T(10));
            var makePort = () => new FakeBulkPort { Statuses = { [a] = TaskStatus.Due }, Slots = { bestand } };

            var blocked = new BulkSchedulingService(makePort())
                .ScheduleAsync([Req(a, 9, 11)]).GetAwaiter().GetResult();
            Assert.Equal(0, blocked.SucceededCount);

            var forcedPort = makePort();
            var forced = new BulkSchedulingService(forcedPort)
                .ScheduleAsync([Req(a, 9, 11)], overrideConflicts: true).GetAwaiter().GetResult();
            Assert.Equal(1, forced.SucceededCount);
            Assert.Single(forcedPort.Persisted);
        }),

        ("DB-Konfliktnetz lehnt eine Buchung ab ⇒ Position wird im Report nachträglich Fehler", () =>
        {
            // Apply hält die Position optimistisch für erfolgreich; die DB (Migration 017)
            // lehnt sie wegen gleichzeitiger Buchung ab ⇒ Service dreht sie auf Fehler.
            var a = Guid.NewGuid();
            var port = new FakeBulkPort { Statuses = { [a] = TaskStatus.Due }, RejectOnPersist = { a } };
            var report = new BulkSchedulingService(port)
                .ScheduleAsync([Req(a, 8, 9)]).GetAwaiter().GetResult();
            Assert.Equal(0, report.SucceededCount);
            Assert.Equal(1, report.FailedCount);
            Assert.True(report.Items.Any(i => i.TaskId == a && !i.Success
                && i.Error!.Contains("Terminkonflikt")));
            Assert.Empty(port.Persisted);   // die abgelehnte Buchung ist NICHT gespeichert
        }),

        ("Nur die Slots der angefragten Techniker werden geladen (kein Fremd-Techniker-Konflikt)", () =>
        {
            var a = Guid.NewGuid();
            var fremderTechSlot = new ScheduleConflicts.Slot(Guid.NewGuid(), Guid.NewGuid(), T(9), T(11));
            var port = new FakeBulkPort { Statuses = { [a] = TaskStatus.Due }, Slots = { fremderTechSlot } };
            var report = new BulkSchedulingService(port)
                .ScheduleAsync([Req(a, 9, 11)]).GetAwaiter().GetResult();
            Assert.Equal(1, report.SucceededCount);   // fremder Techniker filtert raus → kein Konflikt
        }),
    };
}
