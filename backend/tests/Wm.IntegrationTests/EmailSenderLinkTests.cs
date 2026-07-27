using System.Text;
using Wm.Domain.Maintenance;
using Wm.Domain.Messaging;
using Wm.Infrastructure.Mail;

namespace Wm.IntegrationTests;

/// <summary>
/// ADR-0049 (②b) — der Erinnerungs-Sender baut den login-losen Verschiebe-Link nur, wenn
/// eine Aufgabe dahinter steht UND eine öffentliche Basis-URL konfiguriert ist. Der Link
/// trägt einen gültigen Token (dieselbe Signatur, die der öffentliche Endpunkt prüft).
/// Kein DB-/HTTP-Bedarf — reiner Sender gegen einen mitschreibenden Transport.
/// </summary>
public sealed class EmailSenderLinkTests
{
    private sealed class CapturingTransport : IMailTransport
    {
        public OutgoingMail? Last;
        public Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
        { Last = mail; return Task.CompletedTask; }
    }

    private static readonly byte[] Secret = Encoding.UTF8.GetBytes("emailsender-secret-mit-mehr-als-32-zeichen");
    private const string Base = "https://wartung.example.de";

    [Fact]
    public async Task Erinnerung_mit_Aufgabe_enthaelt_gueltigen_Verschiebe_Link()
    {
        var t = new CapturingTransport();
        var sender = new EmailSender(t, Secret, Base);
        var taskId = Guid.NewGuid();

        await sender.SendAsync("kunde@mail.de", ReminderPlanner.ReminderTemplate(7), false, taskId);

        var body = t.Last!.Body;
        var marker = $"{Base}/termin/";
        Assert.Contains(marker, body);
        // Den Token aus dem Body ziehen (bis Zeilenende) und prüfen.
        var start = body.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var token = body[start..].Split('\n')[0].Trim();
        // Z-5: Der Link trägt jetzt seinen Ausstellzeitpunkt mit — er muss frisch und
        // gültig sein (Lebensdauer 90 Tage wie in Produktion).
        var geprueft = RescheduleToken.TryValidate(
            token, Secret, DateTimeOffset.UtcNow, TimeSpan.FromDays(90), acceptLegacy: false);
        Assert.True(geprueft is not null);
        Assert.Equal(taskId, geprueft!.Value.TaskId);
        Assert.False(geprueft.Value.IsLegacy);   // die Mail stellt NIE ein Alt-Format aus
    }

    [Fact]
    public async Task Ohne_Aufgabe_oder_ohne_BasisUrl_kein_Link()
    {
        var t1 = new CapturingTransport();
        await new EmailSender(t1, Secret, Base)
            .SendAsync("kunde@mail.de", ReminderPlanner.TemplateCustomerReminder, false, relatedTaskId: null);
        Assert.DoesNotContain("/termin/", t1.Last!.Body);

        var t2 = new CapturingTransport();
        await new EmailSender(t2, Secret, publicBaseUrl: "")
            .SendAsync("kunde@mail.de", ReminderPlanner.ReminderTemplate(2), false, Guid.NewGuid());
        Assert.DoesNotContain("/termin/", t2.Last!.Body);
    }

    [Fact]
    public async Task Generische_Nachricht_bekommt_keinen_Link()
    {
        var t = new CapturingTransport();
        await new EmailSender(t, Secret, Base)
            .SendAsync("kunde@mail.de", "irgendein_anderes_template", false, Guid.NewGuid());
        Assert.DoesNotContain("/termin/", t.Last!.Body);
    }
}
