using Wm.Domain.Maintenance;
using Wm.Domain.Messaging;
using Wm.Domain.Messaging.Application;

namespace Wm.Infrastructure.Mail;

/// <summary>
/// B8 — Vorlagen für externe Kunden-Mails. Der Port übergibt nur den Template-
/// Namen (keine personalisierten Daten), daher generische, rechtssichere Texte.
/// HTML/Personalisierung ist Folgearbeit; hier zählt der Versandweg.
///
/// WICHTIG: Der Case bezieht sich auf die Planer-Konstante
/// <see cref="ReminderPlanner.TemplateCustomerReminder"/> („customer_reminder") —
/// NICHT auf einen freien Literal. Ein Drift zwischen Planer-Template und dieser
/// Zuordnung ließ die Kunden-Erinnerung stumm in den generischen Fallback fallen
/// (End-to-End-SMTP-Test deckte es auf).
/// </summary>
internal static class MailTemplates
{
    public static (string Subject, string Body) Render(string template, string? rescheduleLink = null)
    {
        // Staffel-Erinnerung (ADR-0048): „customer_reminder:N" → Zeitangabe je Stufe.
        var lead = ReminderPlanner.LeadDaysOf(template);
        if (lead is { } n)
            return CustomerReminder(n, rescheduleLink);
        return template switch
        {
            ReminderPlanner.TemplateCustomerReminder => CustomerReminder(null, rescheduleLink),
            _ => (
                "Nachricht Ihres Fachbetriebs",
                "Guten Tag,\n\nIhr Fachbetrieb hat eine Nachricht für Sie hinterlegt.\n\n"
                + "Mit freundlichen Grüßen\nIhr SHK-Fachbetrieb"),
        };
    }

    private static (string, string) CustomerReminder(int? leadDays, string? rescheduleLink)
    {
        var wann = leadDays switch
        {
            null => "demnächst",
            1 => "morgen",
            2 => "übermorgen",
            7 => "in einer Woche",
            _ => $"in {leadDays} Tagen",
        };
        // ADR-0049 (②b): login-loser Verschiebe-Link in der Erinnerung. Nur wenn der
        // Sender einen Link mitgibt (Aufgabenbezug + konfigurierte Basis-URL vorhanden).
        var verschieben = string.IsNullOrEmpty(rescheduleLink)
            ? ""
            : $"Passt der Zeitraum nicht? Schlagen Sie online einen Wunschtermin vor:\n{rescheduleLink}\n\n";
        return (
            "Erinnerung: Ihre Wartung steht an",
            $"Guten Tag,\n\nfür eine Ihrer Anlagen steht {wann} die regelmäßige Wartung an. "
            + "Ihr Fachbetrieb meldet sich zur Terminabstimmung bei Ihnen.\n\n"
            + verschieben
            + "Mit freundlichen Grüßen\nIhr SHK-Fachbetrieb");
    }
}

/// <summary>
/// B8 — Externer Versand (Kunden-Erinnerungen). Testmodus-Banner im Betreff, wenn
/// die Mail an die Betriebsadresse umgeleitet wurde (SendGate/Vertrag AP 6.2 Nr. 5).
/// </summary>
public sealed class EmailSender(IMailTransport transport, byte[] rescheduleSecret, string publicBaseUrl)
    : IEmailSender
{
    public Task SendAsync(string toEmail, string template, bool testModeBanner,
        Guid? relatedTaskId, CancellationToken ct = default)
    {
        // ADR-0049 (②b): login-losen Verschiebe-Link bauen, wenn eine Aufgabe dahinter
        // steht UND eine öffentliche Basis-URL konfiguriert ist. Signiert mit demselben
        // Geheimnis wie der Feed/Portal — der öffentliche Endpunkt prüft dieselbe Signatur.
        string? link = relatedTaskId is { } taskId && !string.IsNullOrEmpty(publicBaseUrl)
            // Z-5: Der Link trägt seinen Ausstellzeitpunkt signiert mit und läuft damit ab.
            ? RescheduleLink.For(publicBaseUrl, taskId, rescheduleSecret, DateTimeOffset.UtcNow)
            : null;
        var (subject, body) = MailTemplates.Render(template, link);
        if (testModeBanner)
            subject = "[TESTMODUS] " + subject;
        return transport.SendAsync(new OutgoingMail(toEmail, subject, body), ct);
    }
}

/// <summary>B8 — Interner Versand (Wochen-Digest an Büro/Admin). Kein Banner, kein
/// Testmodus — geht immer an die hinterlegte Betriebsadresse.</summary>
public sealed class InternalMailSender(IMailTransport transport) : IInternalMailSender
{
    public Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
        => transport.SendAsync(new OutgoingMail(toEmail, subject, body), ct);
}
