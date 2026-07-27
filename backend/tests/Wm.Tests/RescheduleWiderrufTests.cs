using System.Text;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

/// <summary>
/// Z-5 (Erstprüfung, umgesetzt in Etappe 6) — WIDERRUF des login-losen Verschiebe-Links.
///
/// Vorher gab es keinen Weg, einen einmal verschickten Link abzuschalten. Ging die
/// Erinnerung an die falsche Adresse oder meldete ein Kunde, dass jemand Fremdes den Link
/// hat, konnte man nur zusehen. Jetzt trägt die Aufgabe ein Wasserzeichen: Links, die
/// davor ausgestellt wurden, gelten nicht mehr.
///
/// Diese Tests prüfen die ENTSCHEIDUNG im Service — mit einem Port-Doppel, damit keine
/// Datenbank nötig ist. Dass die Spalte wirklich gesetzt wird und die Mandantentrennung
/// hält, prüfen die Integrationstests.
/// </summary>
public static class RescheduleWiderrufTests
{
    private static readonly byte[] Secret = Encoding.UTF8.GetBytes("test-reschedule-secret-0123456789");
    private static readonly DateOnly Heute = new(2026, 7, 7);
    private static readonly DateTimeOffset Jetzt = new(2026, 7, 7, 9, 0, 0, TimeSpan.Zero);

    private sealed class Uhr : IClock
    {
        public DateOnly Today => Heute;
        public DateTimeOffset Now => Jetzt;
    }

    /// <summary>Port-Doppel: EINE Aufgabe, deren Wasserzeichen der Test vorgibt.</summary>
    private sealed class PortDoppel(Guid taskId, DateTimeOffset? revokedBefore) : ICustomerReschedulePort
    {
        public int SetzeAufrufe { get; private set; }

        public Task<RescheduleView?> GetViewAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(id == taskId
                ? new RescheduleView("Kunde", "Therme", TaskStatus.Scheduled,
                    new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), null,
                    "Betrieb", null, null, null, revokedBefore)
                : null);

        public Task<IReadOnlyList<DateOnly>> GetNearbyDaysAsync(
            Guid id, DateOnly von, DateOnly bis, int max, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DateOnly>>([]);

        public Task<bool> SetRequestedDateAsync(Guid id, DateOnly datum, CancellationToken ct = default)
        {
            SetzeAufrufe++;
            return Task.FromResult(true);
        }
    }

    private static CustomerRescheduleService Dienst(PortDoppel port, bool alteErlauben = true)
        => new(port, Secret, new Uhr(),
               new RescheduleTokenOptions(TimeSpan.FromDays(90), alteErlauben));

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Widerruf: Link von VOR dem Widerruf wird abgewiesen (Ansicht und Eintragen)", () =>
        {
            var task = Guid.NewGuid();
            var alterLink = RescheduleToken.Create(task, Secret, Jetzt.AddDays(-10));
            var port = new PortDoppel(task, revokedBefore: Jetzt.AddDays(-1));
            var dienst = Dienst(port);

            Assert.True(dienst.GetAsync(alterLink).Result is CustomerRescheduleService.ViewResult.Denied);
            Assert.True(dienst.SubmitAsync(alterLink, new DateOnly(2026, 7, 20)).Result
                is CustomerRescheduleService.SubmitResult.Denied);
            // Nichts geschrieben — der Widerruf greift VOR der Fachprüfung.
            Assert.Equal(0, port.SetzeAufrufe);
        }),

        ("Widerruf: ein NEU ausgestellter Link funktioniert danach wieder", () =>
        {
            var task = Guid.NewGuid();
            var port = new PortDoppel(task, revokedBefore: Jetzt.AddDays(-1));
            var neuerLink = RescheduleToken.Create(task, Secret, Jetzt);   // nach dem Widerruf

            Assert.True(Dienst(port).GetAsync(neuerLink).Result is CustomerRescheduleService.ViewResult.Ok);
        }),

        ("Widerruf: ohne Wasserzeichen bleibt alles wie bisher", () =>
        {
            var task = Guid.NewGuid();
            var port = new PortDoppel(task, revokedBefore: null);
            var link = RescheduleToken.Create(task, Secret, Jetzt.AddDays(-10));

            Assert.True(Dienst(port).GetAsync(link).Result is CustomerRescheduleService.ViewResult.Ok);
        }),

        ("Widerruf: Alt-Token ist bei gesetztem Wasserzeichen IMMER tot (fail-closed)", () =>
        {
            // Der entscheidende Fall: ein Alt-Token kann nicht belegen, wann er ausgestellt
            // wurde. Würde man ihn im Zweifel gelten lassen, wäre der Widerruf wertlos —
            // ein Angreifer mit einem alten Link käme weiterhin durch.
            var task = Guid.NewGuid();
            var alt = RescheduleToken.CreateLegacy(task, Secret);
            var port = new PortDoppel(task, revokedBefore: Jetzt.AddDays(-1));

            Assert.True(Dienst(port, alteErlauben: true).GetAsync(alt).Result
                is CustomerRescheduleService.ViewResult.Denied);
        }),

        ("Widerruf: OHNE Wasserzeichen gilt ein Alt-Token während der Übergangsfrist weiter", () =>
        {
            // Gegenprobe zum vorigen Test — sonst wäre nicht belegt, dass die Ablehnung
            // wirklich am Widerruf liegt und nicht am Alt-Format an sich.
            var task = Guid.NewGuid();
            var alt = RescheduleToken.CreateLegacy(task, Secret);
            var port = new PortDoppel(task, revokedBefore: null);

            Assert.True(Dienst(port, alteErlauben: true).GetAsync(alt).Result
                is CustomerRescheduleService.ViewResult.Ok);
        }),

        ("Ablauf: ein zu alter Link wird abgewiesen, ohne die Aufgabe überhaupt zu lesen", () =>
        {
            var task = Guid.NewGuid();
            var port = new PortDoppel(task, revokedBefore: null);
            var uralt = RescheduleToken.Create(task, Secret, Jetzt.AddDays(-100));

            Assert.True(Dienst(port).GetAsync(uralt).Result is CustomerRescheduleService.ViewResult.Denied);
        }),
    };
}
