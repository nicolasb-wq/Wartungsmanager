using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;

namespace Wm.Tests;

file sealed class FakeDefectPort : IDefectPort
{
    public List<DefectService.Opportunity> Open = [];
    public Dictionary<Guid, DefectStatus> Statuses = new();
    public List<(Guid Id, DefectStatus Status)> Updates = [];

    public Task<IReadOnlyList<DefectService.Opportunity>> GetOpenOpportunitiesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DefectService.Opportunity>>(Open);

    public Task<DefectStatus?> GetStatusAsync(Guid defectId, CancellationToken ct = default)
        => Task.FromResult(Statuses.TryGetValue(defectId, out var s) ? s : (DefectStatus?)null);

    public Task UpdateStatusAsync(Guid defectId, DefectStatus target, CancellationToken ct = default)
    {
        Updates.Add((defectId, target));
        Statuses[defectId] = target;
        return Task.CompletedTask;
    }
}

public static class DefectStateMachineTests
{
    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Pipeline-Fluss: open→quoted→done ist erlaubt", () =>
        {
            DefectStateMachine.EnsureTransition(DefectStatus.Open, DefectStatus.Quoted);
            DefectStateMachine.EnsureTransition(DefectStatus.Quoted, DefectStatus.Done);
        }),

        ("open→done ohne Angebot ist verboten (muss über quoted)", () =>
        {
            Assert.False(DefectStateMachine.CanTransition(DefectStatus.Open, DefectStatus.Done));
        }),

        ("done und dismissed sind terminal", () =>
        {
            foreach (DefectStatus to in Enum.GetValues<DefectStatus>())
            {
                Assert.False(DefectStateMachine.CanTransition(DefectStatus.Done, to));
                Assert.False(DefectStateMachine.CanTransition(DefectStatus.Dismissed, to));
            }
        }),

        ("quoted→open (Reaktivierung/Nachverhandlung) ist erlaubt", () =>
        {
            Assert.True(DefectStateMachine.CanTransition(DefectStatus.Quoted, DefectStatus.Open));
        }),

        ("verbotener Übergang wirft InvalidDefectTransitionException mit From/To", () =>
        {
            var ex = Assert.Throws<InvalidDefectTransitionException>(() =>
                DefectStateMachine.EnsureTransition(DefectStatus.Done, DefectStatus.Open));
            Assert.Equal(DefectStatus.Done, ex.From);
            Assert.Equal(DefectStatus.Open, ex.To);
        }),
    };
}

public static class DefectServiceTests
{
    private static DefectService.Opportunity Opp(
        DefectSeverity sev, bool repair, string desc = "Mangel", DefectStatus status = DefectStatus.Open)
        => new(Guid.NewGuid(), Guid.NewGuid(), desc, sev, repair, status);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Pipeline priorisiert: hoher Schweregrad zuerst, dann Reparaturempfehlung", () =>
        {
            var port = new FakeDefectPort
            {
                Open =
                {
                    Opp(DefectSeverity.Low, false, "A-niedrig"),
                    Opp(DefectSeverity.High, false, "B-hoch"),
                    Opp(DefectSeverity.Medium, true, "C-mittel-reparatur"),
                    Opp(DefectSeverity.High, true, "D-hoch-reparatur"),
                },
            };
            var pipe = new DefectService(port).GetOpenPipelineAsync().GetAwaiter().GetResult();
            var reihenfolge = pipe.Items.Select(o => o.Description).ToList();
            Assert.Equal("D-hoch-reparatur", reihenfolge[0]);   // hoch + Reparatur
            Assert.Equal("B-hoch", reihenfolge[1]);             // hoch, keine Reparatur
            Assert.Equal("C-mittel-reparatur", reihenfolge[2]); // mittel
            Assert.Equal("A-niedrig", reihenfolge[3]);          // niedrig
        }),

        ("Pipeline-Aggregate: HighCount und RepairRecommendedCount stimmen", () =>
        {
            var port = new FakeDefectPort
            {
                Open =
                {
                    Opp(DefectSeverity.High, true), Opp(DefectSeverity.High, false),
                    Opp(DefectSeverity.Low, true),
                },
            };
            var pipe = new DefectService(port).GetOpenPipelineAsync().GetAwaiter().GetResult();
            Assert.Equal(3, pipe.OpenCount);
            Assert.Equal(2, pipe.HighCount);
            Assert.Equal(2, pipe.RepairRecommendedCount);
        }),

        ("Leere Pipeline liefert Nullwerte ohne Fehler", () =>
        {
            var pipe = new DefectService(new FakeDefectPort()).GetOpenPipelineAsync().GetAwaiter().GetResult();
            Assert.Equal(0, pipe.OpenCount);
            Assert.Equal(0, pipe.HighCount);
        }),

        ("Statuswechsel erlaubt (open→quoted) wird persistiert", () =>
        {
            var id = Guid.NewGuid();
            var port = new FakeDefectPort { Statuses = { [id] = DefectStatus.Open } };
            new DefectService(port).ChangeStatusAsync(id, DefectStatus.Quoted).GetAwaiter().GetResult();
            Assert.Equal(DefectStatus.Quoted, port.Statuses[id]);
        }),

        ("Statuswechsel verboten (open→done) wirft, Status bleibt", () =>
        {
            var id = Guid.NewGuid();
            var port = new FakeDefectPort { Statuses = { [id] = DefectStatus.Open } };
            Assert.Throws<InvalidDefectTransitionException>(() =>
            {
                try { new DefectService(port).ChangeStatusAsync(id, DefectStatus.Done).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
            Assert.Equal(DefectStatus.Open, port.Statuses[id]);
        }),

        ("Unbekannter Mangel ⇒ DefectNotFoundException", () =>
        {
            Assert.Throws<DefectNotFoundException>(() =>
            {
                try { new DefectService(new FakeDefectPort()).ChangeStatusAsync(Guid.NewGuid(), DefectStatus.Quoted).GetAwaiter().GetResult(); }
                catch (AggregateException e) { throw e.InnerException!; }
            });
        }),
    };
}
