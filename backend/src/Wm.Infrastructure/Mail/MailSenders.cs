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
    public static (string Subject, string Body) Render(string template)
    {
        // Staffel-Erinnerung (ADR-0048): „customer_reminder:N" → Zeitangabe je Stufe.
        var lead = ReminderPlanner.LeadDaysOf(template);
        if (lead is { } n)
            return CustomerReminder(n);
        return template switch
        {
            ReminderPlanner.TemplateCustomerReminder => CustomerReminder(null),
            _ => (
                "Nachricht Ihres Fachbetriebs",
                "Guten Tag,\n\nIhr Fachbetrieb hat eine Nachricht für Sie hinterlegt.\n\n"
                + "Mit freundlichen Grüßen\nIhr SHK-Fachbetrieb"),
        };
    }

    private static (string, string) CustomerReminder(int? leadDays)
    {
        var wann = leadDays switch
        {
            null => "demnächst",
            1 => "morgen",
            2 => "übermorgen",
            7 => "in einer Woche",
            _ => $"in {leadDays} Tagen",
        };
        return (
            "Erinnerung: Ihre Wartung steht an",
            $"Guten Tag,\n\nfür eine Ihrer Anlagen steht {wann} die regelmäßige Wartung an. "
            + "Ihr Fachbetrieb meldet sich zur Terminabstimmung bei Ihnen.\n\n"
            + "Mit freundlichen Grüßen\nIhr SHK-Fachbetrieb");
    }
}

/// <summary>
/// B8 — Externer Versand (Kunden-Erinnerungen). Testmodus-Banner im Betreff, wenn
/// die Mail an die Betriebsadresse umgeleitet wurde (SendGate/Vertrag AP 6.2 Nr. 5).
/// </summary>
public sealed class EmailSender(IMailTransport transport) : IEmailSender
{
    public Task SendAsync(string toEmail, string template, bool testModeBanner, CancellationToken ct = default)
    {
        var (subject, body) = MailTemplates.Render(template);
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
