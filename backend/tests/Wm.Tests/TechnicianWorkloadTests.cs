using Wm.Domain.Maintenance;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

/// <summary>ADR-0051 (④a) — Techniker-Auslastung: Zählregeln (rein, ohne DB).</summary>
public static class TechnicianWorkloadTests
{
    private static readonly DateOnly Today = new(2026, 7, 15);   // Mittwoch
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private static DateTimeOffset At(int y, int m, int d) => new(new DateTime(y, m, d, 8, 0, 0), TimeSpan.Zero);

    private static AssignedTaskRow Row(Guid tech, DateTimeOffset? start, TaskStatus status,
        string customer = "Kunde", string city = "HH") =>
        new(tech, Guid.NewGuid(), start, customer, "Therme", city, status);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Auslastung: kommend/next7/offen korrekt, Kunden eindeutig aus offenen", () =>
        {
            var rows = new List<AssignedTaskRow>
            {
                Row(A, At(2026, 7, 16), TaskStatus.Scheduled, "Meier"),   // morgen ⇒ upcoming + next7
                Row(A, At(2026, 7, 28), TaskStatus.Confirmed, "Schulz"),  // in 13 Tagen ⇒ upcoming, NICHT next7
                Row(A, At(2026, 7, 10), TaskStatus.Completed, "Meier"),   // vergangen ⇒ recentPast
                Row(A, null,            TaskStatus.Due,       "Meier"),   // offen, kein Termin
                Row(A, At(2026, 7, 20), TaskStatus.Cancelled, "Storno"),  // storniert ⇒ zählt NICHT
            };
            var techs = new List<(Guid, string, int)> { (A, "Anton", 15) };

            var o = TechnicianWorkload.Compute(techs, rows, Today).Single();
            Assert.Equal("Anton", o.Name);
            Assert.Equal(15, o.CapacityPerWeek);   // C2 (ADR-0057): Kapazität reicht durch
            Assert.Equal(2, o.UpcomingCount);   // scheduled morgen + confirmed in 13 Tagen
            Assert.Equal(1, o.Next7Count);      // nur morgen
            Assert.Equal(3, o.OpenCount);       // scheduled, confirmed, due (nicht completed/cancelled)
            Assert.Single(o.RecentPast);        // completed vergangen
            // Kunden aus OFFENEN Aufgaben, eindeutig: Meier (due+scheduled), Schulz.
            Assert.True(o.Customers.SequenceEqual(new[] { "Meier", "Schulz" }));
            Assert.True(o.Upcoming[0].Start < o.Upcoming[1].Start);   // aufsteigend
        }),

        ("Techniker ohne Aufgaben: alles null/leer (erscheint trotzdem)", () =>
        {
            var o = TechnicianWorkload.Compute(new List<(Guid, string, int)> { (B, "Berta", 20) },
                new List<AssignedTaskRow>(), Today).Single();
            Assert.Equal((0, 0, 0), (o.UpcomingCount, o.Next7Count, o.OpenCount));
            Assert.Empty(o.Customers);
            Assert.Empty(o.Upcoming);
            Assert.Empty(o.RecentPast);
        }),

        ("Vergangene Termine: absteigend und begrenzt (pastMax)", () =>
        {
            var rows = Enumerable.Range(1, 8)
                .Select(i => Row(A, At(2026, 7, i), TaskStatus.Completed)).ToList();
            var o = TechnicianWorkload.Compute(new List<(Guid, string, int)> { (A, "Anton", 15) }, rows, Today, pastMax: 3).Single();
            Assert.Equal(3, o.RecentPast.Count);
            Assert.True(o.RecentPast[0].Start > o.RecentPast[1].Start);   // neueste zuerst
        }),

        ("Zuordnung strikt je Techniker (keine Fremd-Aufgaben)", () =>
        {
            var rows = new List<AssignedTaskRow> { Row(A, null, TaskStatus.Due, "Nur-A") };
            var res = TechnicianWorkload.Compute(
                new List<(Guid, string, int)> { (A, "Anton", 15), (B, "Berta", 20) }, rows, Today);
            Assert.Equal(1, res.Single(x => x.Id == A).OpenCount);
            Assert.Equal(0, res.Single(x => x.Id == B).OpenCount);
        }),
    };
}
