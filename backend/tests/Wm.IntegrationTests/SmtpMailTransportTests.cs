using System.Net;
using System.Net.Sockets;
using System.Text;
using Wm.Infrastructure.Mail;

namespace Wm.IntegrationTests;

/// <summary>
/// B8/Block-3 — Beweist die LETZTE Meile: SmtpMailTransport spricht per MailKit
/// echtes SMTP mit einem Server. Die Job-Tests fälschten bisher IMailTransport
/// (CountingMailTransport) — der reale SMTP-Weg (Connect/EHLO/MAIL/RCPT/DATA) war
/// nie ausgeführt. Hier läuft ein minimaler In-Process-SMTP-Sink (wie Mailpit,
/// nur klein), gegen den wirklich zugestellt wird.
/// </summary>
public sealed class SmtpMailTransportTests
{
    [Fact]
    public async Task SmtpMailTransport_stellt_via_MailKit_echt_zu()
    {
        await using var sink = new SmtpSink();
        var options = new MailOptions
        {
            Host = "127.0.0.1", Port = sink.Port, UseTls = false,
            FromEmail = "wartung@fachbetrieb.de", FromName = "Wartungsmanager",
        };
        var transport = new SmtpMailTransport(options);

        await transport.SendAsync(new OutgoingMail(
            "kunde@example.de", "Erinnerung: Ihre Wartung steht an", "Guten Tag,\n\nBitte Termin."));

        var mail = await sink.Received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("wartung@fachbetrieb.de", mail.MailFrom);
        Assert.Contains("kunde@example.de", mail.RcptTo);
        Assert.Contains("Subject: Erinnerung: Ihre Wartung steht an", mail.Data);
        Assert.Contains("Bitte Termin.", mail.Data);
    }

    [Fact]
    public async Task EmailSender_rendert_Template_und_Testmodus_Banner_ueber_echtes_SMTP()
    {
        await using var sink = new SmtpSink();
        var options = new MailOptions
        {
            Host = "127.0.0.1", Port = sink.Port, UseTls = false, FromEmail = "wartung@fachbetrieb.de",
        };
        var secret = System.Text.Encoding.UTF8.GetBytes("smtp-test-secret-mit-mehr-als-32-zeichen");
        var sender = new EmailSender(new SmtpMailTransport(options), secret, "https://wartung.example.de");

        // Die ECHTE Planer-Vorlage (customer_reminder), NICHT ein freier Literal —
        // sperrt den Drift, der die Kunden-Erinnerung in den generischen Fallback
        // fallen ließ. testModeBanner=true ⇒ [TESTMODUS] im Betreff.
        var taskId = Guid.NewGuid();
        await sender.SendAsync("betrieb@fachbetrieb.de",
            Wm.Domain.Messaging.ReminderPlanner.TemplateCustomerReminder, testModeBanner: true, taskId);

        var mail = await sink.Received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("betrieb@fachbetrieb.de", mail.RcptTo);
        Assert.Contains("Subject: [TESTMODUS] Erinnerung: Ihre Wartung steht an", mail.Data);
        // ADR-0049 (②b): der login-lose Verschiebe-Link (SPA-Pfad /termin/{token}) steht im Body.
        Assert.Contains("https://wartung.example.de/termin/", mail.Data);
    }
}

/// <summary>Minimaler SMTP-Sink: nimmt genau EINE Mail an und legt sie ab.</summary>
file sealed class SmtpSink : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    public int Port { get; }
    public readonly TaskCompletionSource<CapturedMail> Received =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SmtpSink()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(() => AcceptOneAsync(_cts.Token));
    }

    private async Task AcceptOneAsync(CancellationToken ct)
    {
        try
        {
            using var client = await _listener.AcceptTcpClientAsync(ct);
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };

            await writer.WriteLineAsync("220 sink ESMTP");
            string mailFrom = "", rcptTo = "";
            var data = new StringBuilder();
            string? line;
            while ((line = await reader.ReadLineAsync(ct)) is not null)
            {
                if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("HELO", StringComparison.OrdinalIgnoreCase))
                    await writer.WriteLineAsync("250 OK");
                else if (line.StartsWith("MAIL FROM", StringComparison.OrdinalIgnoreCase))
                { mailFrom = line; await writer.WriteLineAsync("250 OK"); }
                else if (line.StartsWith("RCPT TO", StringComparison.OrdinalIgnoreCase))
                { rcptTo = line; await writer.WriteLineAsync("250 OK"); }
                else if (line.Equals("DATA", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                    while ((line = await reader.ReadLineAsync(ct)) is not null && line != ".")
                        data.AppendLine(line);
                    await writer.WriteLineAsync("250 OK queued");
                }
                else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                { await writer.WriteLineAsync("221 Bye"); break; }
                else
                    await writer.WriteLineAsync("250 OK");
            }
            Received.TrySetResult(new CapturedMail(mailFrom, rcptTo, data.ToString()));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Received.TrySetException(ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        _listener.Stop();
        _cts.Dispose();
    }
}

file sealed record CapturedMail(string MailFrom, string RcptTo, string Data);
