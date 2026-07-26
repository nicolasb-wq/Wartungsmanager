using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace Wm.Infrastructure.Mail;

public sealed class MailOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 1025;             // Mailpit-Default
    public string FromEmail { get; set; } = "wartung@example.de";
    public string FromName { get; set; } = "Wartungsmanager";
    public bool UseTls { get; set; }                  // Dev/Mailpit: aus
    public string? User { get; set; }
    public string? Password { get; set; }

    /// <summary>Z-04: Deckel für Verbindung/Anmeldung/Versand. Ohne ihn wartet ein geblockter
    /// SMTP-Port bis zum TCP-Timeout — in der Sammel-Mahnung je Rechnung erneut.</summary>
    public int TimeoutSeconds { get; set; } = 20;
}

/// <summary>Eine ausgehende Mail. <see cref="AttachmentBytes"/>/<see cref="AttachmentName"/>
/// optional (A2, ADR-0069): gesetzt ⇒ die Mail trägt ein PDF im Anhang (z. B. Angebot/Rechnung).</summary>
public sealed record OutgoingMail(
    string ToEmail, string Subject, string Body,
    byte[]? AttachmentBytes = null, string? AttachmentName = null);

/// <summary>
/// Der Mailserver ist gerade nicht erreichbar / lehnt ab. Zweitprüfung Etappe 1 (Z-04):
/// Gegenstück zu <c>PdfRendererUnavailableException</c> — die zweite externe Abhängigkeit im
/// selben Codepfad. Ohne diesen Typ schlugen MailKit-Ausnahmen (Verbindung, Anmeldung, abgelehnter
/// Empfänger) als nacktes 500 „Interner Fehler" durch, ohne Detail. Für das Büro war das nicht von
/// einem Programmfehler zu unterscheiden — obwohl bei der Mahnung ein erneuter Versuch genau richtig
/// ist, weil der Mahnstand erst NACH erfolgreichem Versand fortgeschrieben wird.
/// </summary>
public sealed class MailUnavailableException(string grund, Exception? inner = null)
    : Exception("Der E-Mail-Versand ist derzeit nicht möglich: " + grund, inner);

/// <summary>Abstrahiert den Versandkanal — SMTP in Prod/Dev, Logging ohne Server.</summary>
public interface IMailTransport
{
    Task SendAsync(OutgoingMail mail, CancellationToken ct = default);

    /// <summary>
    /// Geht diese Mail WIRKLICH raus? Zweitprüfung Etappe 1 (Z-02): der Logging-Fallback gibt
    /// <c>Task.CompletedTask</c> zurück, weshalb die gesamte Kette darüber den Versand als erfolgreich
    /// verbucht — Mahnstufe eskaliert, MAHNGEBÜHR gebucht, Audit sagt „verschickt an kunde@…", API
    /// antwortet 200. Ein Kunde trüge damit eine Gebühr für eine Mahnung, die nie existierte.
    /// In Produktion ist dieser Zustand seit Etappe 1 unmöglich (Program.cs bricht ohne Mail:Host
    /// den Start ab); in Entwicklung/Test bleibt er erlaubt, muss aber ehrlich BENANNT werden.
    /// </summary>
    bool IsRealDelivery => true;
}

/// <summary>B8 — SMTP-Versand via MailKit (Dev: Mailpit auf localhost:1025).</summary>
public sealed class SmtpMailTransport(MailOptions options) : IMailTransport
{
    public async Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(options.FromName, options.FromEmail));
        message.To.Add(MailboxAddress.Parse(mail.ToEmail));
        message.Subject = mail.Subject;
        // A2 (ADR-0069): mit PDF-Anhang ⇒ multipart, sonst wie bisher reiner Text.
        if (mail.AttachmentBytes is { } bytes && !string.IsNullOrEmpty(mail.AttachmentName))
        {
            var builder = new BodyBuilder { TextBody = mail.Body };
            builder.Attachments.Add(mail.AttachmentName, bytes, new ContentType("application", "pdf"));
            message.Body = builder.ToMessageBody();
        }
        else
        {
            message.Body = new TextPart("plain") { Text = mail.Body };
        }

        // Dieser Transport wird nur registriert, wenn Host gesetzt ist (AddWmMail).
        var host = options.Host ?? throw new InvalidOperationException("Mail:Host fehlt.");
        using var client = new SmtpClient
        {
            // Z-04: OHNE Timeout hängt ein geblockter SMTP-Port die Anfrage bis zum TCP-Timeout
            // (unter Linux gut zwei Minuten). Bei der Sammel-Mahnung multipliziert sich das mit der
            // Anzahl der Rechnungen, alles synchron im HTTP-Request.
            Timeout = (int)TimeSpan.FromSeconds(options.TimeoutSeconds).TotalMilliseconds,
        };
        try
        {
            await client.ConnectAsync(host, options.Port,
                options.UseTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);
            if (!string.IsNullOrEmpty(options.User))
                await client.AuthenticateAsync(options.User, options.Password ?? "", ct);
            await client.SendAsync(message, ct);
            await client.DisconnectAsync(true, ct);
        }
        // Z-04: Abbruch durch den Aufrufer bleibt Abbruch (nicht als Serverstörung ausgeben).
        catch (OperationCanceledException) { throw; }
        // Alles, was MailKit/Sockets/TLS werfen können, wird zu EINEM sprechenden Typ. Bewusst breit:
        // die Liste der MailKit-Ausnahmen ist lang (SmtpCommandException, SmtpProtocolException,
        // ServiceNotConnectedException, ServiceNotAuthenticatedException, SocketException,
        // AuthenticationException, IOException …) und jede einzelne bedeutet dasselbe für den Nutzer.
        catch (Exception ex)
        {
            throw new MailUnavailableException(ex.Message, ex);
        }
    }
}

/// <summary>
/// Dev-Fallback ohne SMTP-Server: schreibt die Mail ins Log statt sie zu senden.
/// So läuft die App (und laufen Job-Tests) auch ohne Mailpit — nichts geht
/// versehentlich raus.
/// </summary>
public sealed class LoggingMailTransport(ILogger<LoggingMailTransport> logger) : IMailTransport
{
    /// <summary>Z-02: Hier geht NICHTS raus — und das muss die Kette darüber wissen.</summary>
    public bool IsRealDelivery => false;

    public Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
    {
        logger.LogInformation("MAIL (nicht versandt, kein SMTP konfiguriert) an {To}: {Subject}{Anhang}",
            mail.ToEmail, mail.Subject,
            mail.AttachmentName is { } n ? $" [Anhang: {n}]" : "");
        return Task.CompletedTask;
    }
}
