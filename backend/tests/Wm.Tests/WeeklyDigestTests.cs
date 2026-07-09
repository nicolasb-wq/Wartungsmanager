using Wm.Domain.Messaging;
using static Wm.Domain.Messaging.WeeklyDigest;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

public static class WeeklyDigestTests
{
    private static readonly DateOnly Today = new(2026, 7, 6);   // ein Montag

    private static TaskInfo T(TaskStatus s, string dueFrom, string dueUntil,
        DateTimeOffset? start = null)
        => new(Guid.NewGuid(), s, DateOnly.Parse(dueFrom), DateOnly.Parse(dueUntil), start);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Überfällig: Fenster vorbei + offen zählt; completed/cancelled zählen NICHT", () =>
        {
            var d = Compute([
                T(TaskStatus.Due,       "2026-06-01", "2026-06-30"),
                T(TaskStatus.Scheduled, "2026-05-01", "2026-05-31"),
                T(TaskStatus.Completed, "2026-06-01", "2026-06-30"),
                T(TaskStatus.Cancelled, "2026-06-01", "2026-06-30"),
            ], Today);
            Assert.Equal(2, d.Overdue);
        }),

        ("Fällig diesen Monat: nur Status due im aktuellen Monat, nicht doppelt als überfällig", () =>
        {
            var d = Compute([
                T(TaskStatus.Due, "2026-07-01", "2026-07-31"),   // fällig
                T(TaskStatus.Due, "2026-08-01", "2026-08-31"),   // nächster Monat: nein
                T(TaskStatus.Due, "2026-06-01", "2026-06-30"),   // überfällig, NICHT fällig
            ], Today);
            Assert.Equal(1, d.DueThisMonth);
            Assert.Equal(1, d.Overdue);
        }),

        ("Unbestätigt: nur scheduled mit Beginn in den nächsten 7 Tagen (Grenzen halboffen)", () =>
        {
            DateTimeOffset At(string date) => new(DateOnly.Parse(date), new TimeOnly(8, 0), TimeSpan.Zero);
            var d = Compute([
                T(TaskStatus.Scheduled, "2026-07-01", "2026-07-31", At("2026-07-06")),  // heute: ja
                T(TaskStatus.Scheduled, "2026-07-01", "2026-07-31", At("2026-07-12")),  // Tag 6: ja
                T(TaskStatus.Scheduled, "2026-07-01", "2026-07-31", At("2026-07-13")),  // Tag 7: nein
                T(TaskStatus.Confirmed, "2026-07-01", "2026-07-31", At("2026-07-08")),  // bestätigt: nein
            ], Today);
            Assert.Equal(2, d.UnconfirmedNext7Days);
        }),

        ("Leerer Digest: HasContent=false und beruhigender Text", () =>
        {
            var d = Compute([], Today);
            Assert.False(d.HasContent);
            Assert.True(RenderText(d, "Heizungsbau Andersen").Contains("grünen Bereich"));
        }),

        ("Rendering: korrekte Singular/Plural-Formen und alle drei Zeilen", () =>
        {
            var text = RenderText(new Digest(1, 3, 2), "Sanitär Berg");
            Assert.True(text.Contains("1 Wartung ist ÜBERFÄLLIG"), "Singular überfällig");
            Assert.True(text.Contains("3 Wartungen diesen Monat"), "Plural fällig");
            Assert.True(text.Contains("2 Termine") && text.Contains("unbestätigt"));
        }),
    };
}
