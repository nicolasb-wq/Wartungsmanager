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
}

/// <summary>Eine ausgehende Mail. <see cref="AttachmentBytes"/>/<see cref="AttachmentName"/>
/// optional (A2, ADR-0069): gesetzt ⇒ die Mail trägt ein PDF im Anhang (z. B. Angebot/Rechnung).</summary>
public sealed record OutgoingMail(
    string ToEmail, string Subject, string Body,
    byte[]? AttachmentBytes = null, string? AttachmentName = null);

/// <summary>Abstrahiert den Versandkanal — SMTP in Prod/Dev, Logging ohne Server.</summary>
public interface IMailTransport
{
    Task SendAsync(OutgoingMail mail, CancellationToken ct = default);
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
        using var client = new SmtpClient();
        await client.ConnectAsync(host, options.Port,
            options.UseTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);
        if (!string.IsNullOrEmpty(options.User))
            await client.AuthenticateAsync(options.User, options.Password ?? "", ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}

/// <summary>
/// Dev-Fallback ohne SMTP-Server: schreibt die Mail ins Log statt sie zu senden.
/// So läuft die App (und laufen Job-Tests) auch ohne Mailpit — nichts geht
/// versehentlich raus.
/// </summary>
public sealed class LoggingMailTransport(ILogger<LoggingMailTransport> logger) : IMailTransport
{
    public Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
    {
        logger.LogInformation("MAIL (nicht versandt, kein SMTP konfiguriert) an {To}: {Subject}{Anhang}",
            mail.ToEmail, mail.Subject,
            mail.AttachmentName is { } n ? $" [Anhang: {n}]" : "");
        return Task.CompletedTask;
    }
}
