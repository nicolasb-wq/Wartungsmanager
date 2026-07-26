using Wm.Domain.Maintenance;
using Wm.Domain.Messaging;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

/// <summary>
/// TIEFENPRÜFUNG — Zeitzonen-Randfall an der Tagesgrenze.
///
/// Seit Review-Phase 2 ist „heute" die BERLINER Kalenderdatum (WmTime.Today()). Die
/// Termin-Einordnung in WeeklyDigest.Compute und TechnicianWorkload.Compute bucketet den
/// Termin-Zeitpunkt aber nach dem UTC-Kalendertag (DateOnly.FromDateTime(x.UtcDateTime)).
///
/// Beide Maßstäbe stimmen nur überein, solange der Termin NICHT zwischen lokal 00:00 und
/// dem UTC-Versatz (Sommer +02:00, Winter +01:00) liegt. Ein Termin am 15.07. um 00:30
/// Berliner Zeit ist in UTC der 14.07. 22:30 — er fällt also auf den UTC-VORTAG und wird
/// gegen ein Berliner „heute" als VERGANGEN eingestuft, obwohl er heute stattfindet.
///
/// Diese Tests fixieren das korrekte (Berliner) Verhalten. Vor dem Fix schlagen sie fehl.
/// </summary>
public static class ZeitzonenGrenzeTests
{
    // Mittwoch, 15.07.2026 — Sommerzeit in Berlin (CEST = UTC+02:00).
    private static readonly DateOnly HeuteBerlin = new(2026, 7, 15);
    private static readonly Guid Tech = Guid.NewGuid();

    /// <summary>Termin am 15.07. um 00:30 BERLINER Zeit ⇒ UTC 14.07. 22:30.</summary>
    private static readonly DateTimeOffset HeuteFrueh0030Berlin =
        new(new DateTime(2026, 7, 15, 0, 30, 0), TimeSpan.FromHours(2));

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Techniker-Übersicht: Termin heute 00:30 Berlin gilt als KOMMEND, nicht als vergangen", () =>
        {
            var rows = new List<AssignedTaskRow>
            {
                new(Tech, Guid.NewGuid(), HeuteFrueh0030Berlin, "Notdienst-Kunde", "Therme", "HH",
                    TaskStatus.Scheduled),
            };
            var techs = new List<(Guid, string, int)> { (Tech, "Anton", 15) };

            var o = TechnicianWorkload.Compute(techs, rows, HeuteBerlin).Single();

            // Der Termin ist HEUTE (Berliner Kalendertag) ⇒ gehört zu den kommenden Terminen
            // und in das 7-Tage-Fenster, NICHT in die Vergangenheitsliste.
            Assert.Equal(1, o.UpcomingCount);
            Assert.Equal(1, o.Next7Count);
            Assert.Empty(o.RecentPast);
        }),

        ("Wochen-Digest: unbestätigter Termin heute 00:30 Berlin wird mitgezählt", () =>
        {
            var tasks = new List<WeeklyDigest.TaskInfo>
            {
                new(Guid.NewGuid(), TaskStatus.Scheduled,
                    DueFrom: HeuteBerlin, DueUntil: HeuteBerlin.AddDays(30),
                    ScheduledStart: HeuteFrueh0030Berlin),
            };

            var d = WeeklyDigest.Compute(tasks, HeuteBerlin);

            // Termin liegt im Fenster [heute, heute+7) ⇒ das Büro soll nachfassen.
            Assert.Equal(1, d.UnconfirmedNext7Days);
        }),
    };
}
