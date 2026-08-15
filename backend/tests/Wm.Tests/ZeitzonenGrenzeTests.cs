using Wm.Domain.Common;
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

        // --- Jahres-Auswertung: WmZone.YearStartUtc richtet Jahres-Filter am BERLINER
        //     Kalenderjahr aus (P-01). Belege der ersten Nachtstunde des 1.1. dürfen nicht
        //     ins Vorjahr rutschen. Die Assertions schlagen fehl, wenn YearStartUtc auf die
        //     alte UTC-Mitternachtsgrenze (new DateTimeOffset(year,1,1,…,Zero)) zurückfällt. ---
        ("YearStartUtc: die Jahresgrenze ist auf den Berliner 1.1. 00:00 zurückführbar", () =>
        {
            // Rundlauf ist tzdata-unabhängig: der zurückgegebene UTC-Zeitpunkt fällt in Berlin
            // auf den 1.1., und eine Stunde früher noch auf den 31.12. des Vorjahres.
            Assert.Equal(new DateOnly(2026, 1, 1), WmZone.LocalDate(WmZone.YearStartUtc(2026)));
            Assert.Equal(new DateOnly(2025, 12, 31), WmZone.LocalDate(WmZone.YearStartUtc(2026).AddHours(-1)));
        }),

        ("YearStartUtc: Beleg am 1.1. 00:30 Berlin (Winter) zählt ins neue Jahr, nicht ins Vorjahr", () =>
        {
            // 1.1.2026 00:30 Berliner Zeit (Winter, CET = UTC+01:00) = 31.12.2025 23:30 UTC.
            var berlinNeujahrFrueh = new DateTimeOffset(new DateTime(2026, 1, 1, 0, 30, 0), TimeSpan.FromHours(1));
            Assert.Equal(new DateOnly(2026, 1, 1), WmZone.LocalDate(berlinNeujahrFrueh));   // ist wirklich Berliner 1.1.
            // Mit korrekter Berliner Grenze liegt der Beleg im Fenster [2026, 2027) — mit der
            // alten UTC-Grenze (2026-01-01T00:00Z) läge derselbe Instant (23:30 UTC am 31.12.)
            // NOCH im Jahr 2025 und dieser Vergleich schlüge fehl.
            Assert.True(berlinNeujahrFrueh >= WmZone.YearStartUtc(2026));
            Assert.True(berlinNeujahrFrueh < WmZone.YearStartUtc(2027));
        }),

        // --- Reminder-Tageslimit: WmZone.DayStartUtc richtet das „seit Tagesbeginn"-Fenster am
        //     BERLINER Kalendertag aus. Fiele es auf die UTC-Mitternacht zurück, zählte ein Lauf
        //     zwischen 00:00 und 02:00 Berlin den heutigen Versand zu niedrig (Limit greift zu spät). ---
        ("DayStartUtc: der Tagesbeginn ist auf den Berliner 00:00 des Tages zurückführbar", () =>
        {
            var tag = new DateOnly(2026, 7, 15);
            Assert.Equal(tag, WmZone.LocalDate(WmZone.DayStartUtc(tag)));
            Assert.Equal(new DateOnly(2026, 7, 14), WmZone.LocalDate(WmZone.DayStartUtc(tag).AddHours(-1)));
        }),

        ("DayStartUtc: eine Mail um 00:30 Berlin (Sommer) zählt in DENSELBEN Tag, nicht in den vorigen", () =>
        {
            // 15.07.2026 00:30 Berliner Zeit (Sommer, CEST = UTC+02:00) = 14.07.2026 22:30 UTC.
            var berlinFrueh = new DateTimeOffset(new DateTime(2026, 7, 15, 0, 30, 0), TimeSpan.FromHours(2));
            Assert.Equal(new DateOnly(2026, 7, 15), WmZone.LocalDate(berlinFrueh));   // ist wirklich Berliner 15.07.
            // Mit korrekter Berliner Grenze liegt die Mail im Fenster des 15.07. — mit der alten
            // UTC-Grenze (2026-07-15T00:00Z) läge derselbe Instant (22:30 UTC am 14.07.) NOCH vor
            // dem Fensterbeginn und würde für „heute" nicht mitgezählt.
            Assert.True(berlinFrueh >= WmZone.DayStartUtc(new DateOnly(2026, 7, 15)));
            Assert.True(berlinFrueh < WmZone.DayStartUtc(new DateOnly(2026, 7, 16)));
        }),
    };
}
