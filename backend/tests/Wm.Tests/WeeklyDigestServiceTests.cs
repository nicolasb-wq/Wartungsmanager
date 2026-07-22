using Wm.Domain.Crm;                        // RetentionPolicy
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;   // IClock
using Wm.Tests.Fakes;                      // FixedClock
using Wm.Domain.Messaging;
using Wm.Domain.Messaging.Application;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Tests;

file sealed class FakeDigestData(
    DigestRecipient? recipient,
    IReadOnlyList<WeeklyDigest.TaskInfo> tasks,
    int retentionDue = 0) : IWeeklyDigestDataPort
{
    public Task<DigestRecipient?> GetRecipientAsync(CancellationToken ct = default)
        => Task.FromResult(recipient);
    public Task<IReadOnlyList<WeeklyDigest.TaskInfo>> GetTasksAsync(CancellationToken ct = default)
        => Task.FromResult(tasks);
    public Task<int> GetRetentionDueCountAsync(int retentionYears, CancellationToken ct = default)
        => Task.FromResult(retentionDue);
}

file sealed class CapturingMail : IInternalMailSender
{
    public int Count { get; private set; }
    public string? LastTo { get; private set; }
    public string? LastSubject { get; private set; }
    public string? LastBody { get; private set; }

    public Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
    {
        Count++;
        LastTo = toEmail; LastSubject = subject; LastBody = body;
        return Task.CompletedTask;
    }
}

/// <summary>
/// AP 6.2 Nr. 6 — Tests für den WeeklyDigestService. Prüfen NICHT die Zähllogik
/// (das macht WeeklyDigestTests), sondern die ORCHESTRIERUNGS-Entscheidungen:
/// Empfänger fehlt/leer, leerer Digest wird trotzdem gesendet, Betreff trägt die
/// Kernzahlen, Rendering geht an die richtige Adresse.
/// </summary>
public static class WeeklyDigestServiceTests
{
    private static readonly DateOnly Today = new(2026, 7, 6);   // ein Montag
    private static readonly DigestRecipient Buero = new("Heizungsbau Andersen", "buero@andersen.de");
    private static readonly RetentionPolicy Pol = new(10);

    private static WeeklyDigest.TaskInfo Task(TaskStatus s, string from, string until,
        DateTimeOffset? start = null)
        => new(Guid.NewGuid(), s, DateOnly.Parse(from), DateOnly.Parse(until), start);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Kein Empfänger hinterlegt ⇒ nichts senden, kein Fehler (Skipped)", () =>
        {
            var mail = new CapturingMail();
            var svc = new WeeklyDigestService(new FakeDigestData(null, []), mail, new FixedClock(Today), Pol);
            var result = svc.RunAsync().GetAwaiter().GetResult();
            Assert.False(result.Sent);
            Assert.Equal(0, mail.Count);
            Assert.True(result.SkippedReason!.Contains("Adresse"));
        }),

        ("Leere Empfängeradresse ⇒ Skipped (kein Versand an \"\")", () =>
        {
            var mail = new CapturingMail();
            var data = new FakeDigestData(new DigestRecipient("Betrieb", "   "), []);
            var svc = new WeeklyDigestService(data, mail, new FixedClock(Today), Pol);
            var result = svc.RunAsync().GetAwaiter().GetResult();
            Assert.False(result.Sent);
            Assert.Equal(0, mail.Count);
        }),

        ("Leerer Digest wird DENNOCH gesendet (beruhigende Montags-Mail)", () =>
        {
            var mail = new CapturingMail();
            var svc = new WeeklyDigestService(new FakeDigestData(Buero, []), mail, new FixedClock(Today), Pol);
            var result = svc.RunAsync().GetAwaiter().GetResult();
            Assert.True(result.Sent);
            Assert.Equal(1, mail.Count);
            Assert.False(result.Digest.HasContent);
            Assert.True(mail.LastSubject!.Contains("grünen Bereich"), "Betreff signalisiert Entwarnung");
            Assert.True(mail.LastBody!.Contains("grünen Bereich"));
            Assert.Equal("buero@andersen.de", mail.LastTo);
        }),

        ("Digest mit Inhalt: Betreff trägt Kernzahlen, Body die drei Zeilen", () =>
        {
            var mail = new CapturingMail();
            var tasks = new[]
            {
                Task(TaskStatus.Due,       "2026-06-01", "2026-06-30"),                    // überfällig
                Task(TaskStatus.Due,       "2026-07-01", "2026-07-31"),                    // fällig
                Task(TaskStatus.Scheduled, "2026-07-01", "2026-07-31",
                     new DateTimeOffset(2026, 7, 8, 8, 0, 0, TimeSpan.Zero)),              // unbestätigt (in 2 Tagen)
            };
            var svc = new WeeklyDigestService(new FakeDigestData(Buero, tasks), mail, new FixedClock(Today), Pol);
            var result = svc.RunAsync().GetAwaiter().GetResult();

            Assert.True(result.Sent);
            Assert.Equal(1, result.Digest.Overdue);
            Assert.Equal(1, result.Digest.DueThisMonth);
            Assert.Equal(1, result.Digest.UnconfirmedNext7Days);
            Assert.True(mail.LastSubject!.Contains("1 überfällig"), "Betreff nennt Überfällige");
            Assert.True(mail.LastSubject!.Contains("1 fällig"), "Betreff nennt Fällige");
            Assert.True(mail.LastBody!.Contains("ÜBERFÄLLIG"));
        }),

        ("Der Digest rendert mit dem ORG-Namen des Empfängers (nicht hartkodiert)", () =>
        {
            var mail = new CapturingMail();
            var data = new FakeDigestData(new DigestRecipient("Sanitär Berg GmbH", "chef@berg.de"), []);
            var svc = new WeeklyDigestService(data, mail, new FixedClock(Today), Pol);
            svc.RunAsync().GetAwaiter().GetResult();
            Assert.True(mail.LastBody!.Contains("Sanitär Berg GmbH"), "Org-Name muss im Text stehen");
        }),

        ("Vorschau (ADR-0043): rendert Betreff + Text, sendet aber NICHT", () =>
        {
            var mail = new CapturingMail();
            var svc = new WeeklyDigestService(new FakeDigestData(Buero, [], retentionDue: 2), mail, new FixedClock(Today), Pol);
            var result = svc.PreviewAsync().GetAwaiter().GetResult();
            Assert.False(result.Sent);                       // Vorschau sendet nie
            Assert.Equal(0, mail.Count);
            Assert.True(result.SkippedReason is null);       // Empfänger vorhanden ⇒ kein Skip
            Assert.True(result.Body is not null);
            Assert.True(result.Body!.Contains("Datenaufbewahrung"));   // Retention-Zeile in der Vorschau
            Assert.Equal(2, result.Digest.RetentionDue);
        }),

        ("Fällige Datenaufbewahrung ⇒ eigene Zeile im Digest; leerer Task-Digest gilt NICHT als grün (ADR-0041)", () =>
        {
            var mail = new CapturingMail();
            // Keine Aufgaben, aber 2 Kunden zur Anonymisierung fällig ⇒ HasContent, Zeile im Body.
            var svc = new WeeklyDigestService(new FakeDigestData(Buero, [], retentionDue: 2), mail, new FixedClock(Today), Pol);
            var result = svc.RunAsync().GetAwaiter().GetResult();
            Assert.True(result.Sent);
            Assert.Equal(2, result.Digest.RetentionDue);
            Assert.True(result.Digest.HasContent, "Retention-Rückstand ist Inhalt, nicht „grüner Bereich\"");
            Assert.False(mail.LastSubject!.Contains("grünen Bereich"), "Betreff darf keine Entwarnung geben");
            Assert.True(mail.LastBody!.Contains("Datenaufbewahrung"), "Body trägt die Retention-Zeile");
            Assert.True(mail.LastBody!.Contains("Kunden"), "Plural bei 2 Kunden");
        }),
    };
}
