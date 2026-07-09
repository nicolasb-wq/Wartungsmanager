using Wm.Domain.Maintenance;
using static Wm.Domain.Maintenance.ScheduleConflicts;

namespace Wm.Tests;

public static class ScheduleConflictTests
{
    private static readonly Guid Tech = Guid.NewGuid();
    private static DateTimeOffset T(int h, int m = 0)
        => new(2026, 8, 3, h, m, 0, TimeSpan.FromHours(2));
    private static Slot S(int von, int bis, Guid? tech = null, Guid? task = null)
        => new(task ?? Guid.NewGuid(), tech ?? Tech, T(von), T(bis));

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Echte Überlappung wird erkannt, Überlappungsfenster stimmt", () =>
        {
            var c = FindConflicts(S(9, 11), [S(10, 12)]);
            Assert.Single(c);
            Assert.Equal(T(10), c[0].OverlapStart);
            Assert.Equal(T(11), c[0].OverlapEnd);
        }),

        ("Anschlusstermine (Ende == Beginn) sind KEIN Konflikt — halboffene Intervalle", () =>
        {
            Assert.Empty(FindConflicts(S(9, 10), [S(8, 9), S(10, 11)]));
        }),

        ("Vollständige Umschließung in beide Richtungen ist ein Konflikt", () =>
        {
            Assert.Single(FindConflicts(S(9, 12), [S(10, 11)]));   // neu umschließt alt
            Assert.Single(FindConflicts(S(10, 11), [S(9, 12)]));   // alt umschließt neu
        }),

        ("Anderer Techniker zur selben Zeit ist KEIN Konflikt", () =>
        {
            Assert.Empty(FindConflicts(S(9, 11), [S(9, 11, tech: Guid.NewGuid())]));
        }),

        ("Umterminierung: derselbe Task kollidiert nicht mit seinem alten Slot", () =>
        {
            var taskId = Guid.NewGuid();
            Assert.Empty(FindConflicts(S(9, 11, task: taskId), [S(9, 10, task: taskId)]));
        }),

        ("Mehrere Konflikte werden alle gemeldet (für die 409-Detailantwort)", () =>
        {
            Assert.Equal(2, FindConflicts(S(8, 12), [S(8, 9), S(11, 13), S(13, 14)]).Count);
        }),

        ("Zeitzonen-sicher: 10:00+02:00 kollidiert mit 08:30Z (identischer Zeitpunktbereich)", () =>
        {
            var utcSlot = new Slot(Guid.NewGuid(), Tech,
                new DateTimeOffset(2026, 8, 3, 8, 30, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 8, 3, 9, 30, 0, TimeSpan.Zero));
            Assert.Single(FindConflicts(S(10, 11), [utcSlot]));   // 10 MESZ = 8 UTC
        }),

        ("Ungültiges Fenster (Ende <= Beginn) wird abgewiesen", () =>
        {
            Assert.Throws<ArgumentException>(() => FindConflicts(S(11, 11), []));
        }),
    };
}
