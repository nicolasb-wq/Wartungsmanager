using Wm.Domain.Maintenance;
using static Wm.Domain.Maintenance.BulkScheduler;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

public static class BulkSchedulerTests
{
    private static readonly Guid Tech = Guid.NewGuid();
    private static DateTimeOffset T(int h) => new(2026, 8, 3, h, 0, 0, TimeSpan.FromHours(2));
    private static Request Req(Guid task, int von, int bis, Guid? tech = null)
        => new(task, tech ?? Tech, T(von), T(bis));

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Happy Path: zwei fällige Aufgaben, disjunkte Slots ⇒ beide erfolgreich", () =>
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            var report = Apply(
                [Req(a, 8, 9), Req(b, 9, 10)],
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Due, [b] = TaskStatus.Postponed },
                []);
            Assert.Equal(2, report.SucceededCount);
        }),

        ("Teilfehler: ungültiger Status bricht den Batch NICHT ab", () =>
        {
            var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var report = Apply(
                [Req(a, 8, 9), Req(b, 9, 10), Req(c, 10, 11)],
                new Dictionary<Guid, TaskStatus>
                    { [a] = TaskStatus.Due, [b] = TaskStatus.Completed, [c] = TaskStatus.Due },
                []);
            Assert.Equal(2, report.SucceededCount);
            Assert.Equal(1, report.FailedCount);
            Assert.True(report.Items[1].Error!.Contains("Completed"),
                "Fehlermeldung muss den Status nennen");
        }),

        ("Unbekannte Aufgabe ⇒ Teilfehler mit sprechender Meldung", () =>
        {
            var report = Apply([Req(Guid.NewGuid(), 8, 9)],
                new Dictionary<Guid, TaskStatus>(), []);
            Assert.Equal(1, report.FailedCount);
            Assert.Equal("Aufgabe nicht gefunden.", report.Items[0].Error);
        }),

        ("Konflikt mit Bestand blockiert ohne Override — mit Override erlaubt", () =>
        {
            var a = Guid.NewGuid();
            var bestand = new ScheduleConflicts.Slot(Guid.NewGuid(), Tech, T(8), T(10));
            var status = new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Due };
            var blocked = Apply([Req(a, 9, 11)], status, [bestand]);
            Assert.Equal(1, blocked.FailedCount);
            Assert.Single(blocked.Items[0].Conflicts);
            var forced = Apply([Req(a, 9, 11)], status, [bestand], overrideConflicts: true);
            Assert.Equal(1, forced.SucceededCount);
            Assert.Single(forced.Items[0].Conflicts);   // Konflikt wird trotzdem gemeldet
        }),

        ("Intra-Batch-Konflikt: zweite Position auf denselben Slot wird abgewiesen", () =>
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            var report = Apply(
                [Req(a, 8, 10), Req(b, 9, 11)],   // b überlappt a AUS DEMSELBEN BATCH
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Due, [b] = TaskStatus.Due },
                []);
            Assert.True(report.Items[0].Success);
            Assert.False(report.Items[1].Success);
            Assert.Equal(a, report.Items[1].Conflicts[0].ExistingTaskId);
        }),

        ("Intra-Batch auf VERSCHIEDENE Techniker: kein Konflikt", () =>
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            var report = Apply(
                [Req(a, 8, 10), Req(b, 9, 11, tech: Guid.NewGuid())],
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Due, [b] = TaskStatus.Due },
                []);
            Assert.Equal(2, report.SucceededCount);
        }),

        ("Fehlgeschlagene Position belegt KEINEN Slot für Folge-Positionen", () =>
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            var report = Apply(
                [Req(a, 8, 10), Req(b, 8, 10)],   // a scheitert am Status, b will denselben Slot
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Cancelled, [b] = TaskStatus.Due },
                []);
            Assert.False(report.Items[0].Success);
            Assert.True(report.Items[1].Success, "Slot des gescheiterten a darf b nicht blockieren");
        }),

        ("Review-Befund: DOPPELTE TaskId im selben Batch ⇒ zweite Position ist Teilfehler", () =>
        {
            // Gefahr: FindConflicts überspringt Slots derselben Task (Umterminierungs-
            // Ausnahme) — dadurch würde dieselbe Aufgabe zweimal terminiert
            // (z. B. auf zwei verschiedene Techniker) und last-wins gewinnt still.
            var a = Guid.NewGuid();
            var report = Apply(
                [Req(a, 8, 9), Req(a, 9, 10, tech: Guid.NewGuid())],
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Due }, []);
            Assert.True(report.Items[0].Success);
            Assert.False(report.Items[1].Success, "zweite Position derselben Task muss scheitern");
            Assert.True(report.Items[1].Error!.Contains("doppelt"),
                "Fehlermeldung muss auf Duplikat hinweisen");
        }),

        ("Ungültiges Zeitfenster ⇒ Teilfehler statt Exception (Batch-Robustheit)", () =>
        {
            var a = Guid.NewGuid();
            var report = Apply([Req(a, 9, 9)],
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Due }, []);
            Assert.Equal(1, report.FailedCount);
        }),

        ("Review-Befund: UMTERMINIERUNG einer bereits terminierten Aufgabe muss gelingen", () =>
        {
            // Live-Repro dieses Reviews: status=Scheduled schlug mit
            // 'Scheduled → Scheduled nicht erlaubt' fehl, obwohl ScheduleConflicts
            // die Umterminierungs-Ausnahme (gleiche TaskId) explizit vorsieht und
            // die BulkScheduler-Doku 'scheduled → scheduled' zusagt.
            var a = Guid.NewGuid();
            var report = Apply([Req(a, 8, 9)],
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Scheduled }, []);
            Assert.True(report.Items[0].Success,
                $"Umterminierung muss erlaubt sein, war: {report.Items[0].Error}");
        }),

        ("Umterminierung: alter Slot derselben Aufgabe zählt NICHT als Konflikt, fremder schon", () =>
        {
            var a = Guid.NewGuid();
            var fremde = Guid.NewGuid();
            // Bestand: a liegt 8–9, fremde Aufgabe 10–11 (gleicher Techniker)
            var bestand = new[]
            {
                new ScheduleConflicts.Slot(a, Tech, T(8), T(9)),
                new ScheduleConflicts.Slot(fremde, Tech, T(10), T(11)),
            };
            // a auf 8:30–9:30 verschieben: überlappt NUR den eigenen alten Slot ⇒ ok
            var ok = Apply(
                [new Request(a, Tech, T(8).AddMinutes(30), T(9).AddMinutes(30))],
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Scheduled }, bestand);
            Assert.True(ok.Items[0].Success, "eigener alter Slot darf nicht blockieren");
            // a auf 10:00–10:30 verschieben: kollidiert mit fremder Aufgabe ⇒ Teilfehler
            var konflikt = Apply(
                [new Request(a, Tech, T(10), T(10).AddMinutes(30))],
                new Dictionary<Guid, TaskStatus> { [a] = TaskStatus.Scheduled }, bestand);
            Assert.False(konflikt.Items[0].Success, "fremder Slot muss weiter blockieren");
        }),

        ("Kein Freibrief: Confirmed/InProgress/Completed bleiben NICHT umterminierbar", () =>
        {
            // Die Umterminierungs-Ausnahme gilt NUR für Scheduled — sonst würde der
            // Fix versehentlich weitere Zustände öffnen (Mutations-Gegenprobe).
            foreach (var s in new[] { TaskStatus.Confirmed, TaskStatus.InProgress,
                                      TaskStatus.Completed, TaskStatus.Cancelled })
            {
                var t = Guid.NewGuid();
                var report = Apply([Req(t, 8, 9)],
                    new Dictionary<Guid, TaskStatus> { [t] = s }, []);
                Assert.False(report.Items[0].Success, $"{s} darf nicht zuweisbar sein");
            }
        }),
    };
}
