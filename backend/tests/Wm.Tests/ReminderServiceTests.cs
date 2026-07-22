using Wm.Domain.Maintenance.Application;
using Wm.Domain.Messaging;
using Wm.Domain.Messaging.Application;
using static Wm.Domain.Messaging.ReminderPlanner;
using Wm.Tests.Fakes;

namespace Wm.Tests;

// ---- Fakes ----------------------------------------------------------------

file sealed class FakeReminderData(OrgReminderSettings settings) : IReminderDataPort
{
    public List<ReminderCandidate> Candidates = [];
    public List<ExistingNotification> Existing = [];
    public List<PlannedNotification> Enqueued = [];

    public Task<OrgReminderSettings> GetSettingsAsync(CancellationToken ct = default) => Task.FromResult(settings);
    public Task<IReadOnlyList<ReminderCandidate>> GetCandidatesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ReminderCandidate>>(Candidates);
    public Task<IReadOnlyList<ExistingNotification>> GetExistingAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ExistingNotification>>(Existing);
    public Task<bool> EnqueueAsync(PlannedNotification n, CancellationToken ct = default)
    {
        // Unique-Index-Spiegel: (template, task, customer) nur einmal
        bool dup = Enqueued.Any(e => e.Template == n.Template
            && e.TaskId == n.TaskId && e.CustomerId == n.CustomerId);
        if (dup) return Task.FromResult(false);
        Enqueued.Add(n);
        Existing.Add(new ExistingNotification(n.Template, n.TaskId, n.CustomerId));
        return Task.FromResult(true);
    }
}

file sealed class FakeSendData : ISendDataPort
{
    public bool GlobalPaused;
    public required OrgReminderSettings Settings;
    public List<QueuedNotification> Queued = [];
    public HashSet<Guid> RevokedConsent = [];
    public int AlreadySentToday;
    public List<(Guid Id, string Email)> Sent = [];
    public List<(Guid Id, string Reason)> Blocked = [];

    public Task<bool> IsGlobalSendPausedAsync(CancellationToken ct = default) => Task.FromResult(GlobalPaused);
    public Task<OrgReminderSettings> GetSettingsAsync(CancellationToken ct = default) => Task.FromResult(Settings);
    public Task<IReadOnlyList<QueuedNotification>> GetQueuedExternalAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<QueuedNotification>>(Queued);
    public Task<int> CountSentTodayAsync(CancellationToken ct = default) => Task.FromResult(AlreadySentToday);
    public Task<bool> HasValidConsentAsync(Guid customerId, CancellationToken ct = default)
        => Task.FromResult(!RevokedConsent.Contains(customerId));
    public Task MarkSentAsync(Guid id, string email, CancellationToken ct = default)
    { Sent.Add((id, email)); return Task.CompletedTask; }
    public Task MarkBlockedAsync(Guid id, string reason, CancellationToken ct = default)
    { Blocked.Add((id, reason)); return Task.CompletedTask; }
}

file sealed class CountingEmailSender : IEmailSender
{
    public int Count; public int TestModeCount; public readonly List<Guid?> TaskIds = [];
    public Task SendAsync(string to, string template, bool testModeBanner,
        Guid? relatedTaskId, CancellationToken ct = default)
    { Count++; if (testModeBanner) TestModeCount++; TaskIds.Add(relatedTaskId); return Task.CompletedTask; }
}

// ---- Tests ----------------------------------------------------------------

public static class ReminderServiceTests
{
    private static readonly Guid Org = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 7, 7);

    private static OrgReminderSettings Settings(bool enabled = true, bool testMode = false, int lead = 14)
        => new(Org, enabled, testMode, "betrieb@firma.de", [lead]);

    private static ReminderCandidate Cand(Guid customerId, int dueInDays = 10)
        => new(Guid.NewGuid(), Today.AddDays(dueInDays), customerId, "kunde@mail.de", true);

    private static QueuedNotification Q(Guid customerId, string email = "kunde@mail.de")
        => new(Guid.NewGuid(), TemplateCustomerReminder, customerId, email, Guid.NewGuid());

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        // ---- Planungs-Service ----
        ("Planung reiht fällige Erinnerungen ein und meldet die Anzahl", () =>
        {
            var data = new FakeReminderData(Settings()) { Candidates = { Cand(Guid.NewGuid()), Cand(Guid.NewGuid()) } };
            var svc = new ReminderPlanningService(data, new FixedClock(Today));
            Assert.Equal(2, svc.PlanAsync().GetAwaiter().GetResult());
            Assert.Equal(2, data.Enqueued.Count);
        }),

        ("Planung ist idempotent: zweiter Lauf reiht nichts Zusätzliches ein", () =>
        {
            var data = new FakeReminderData(Settings()) { Candidates = { Cand(Guid.NewGuid()) } };
            var svc = new ReminderPlanningService(data, new FixedClock(Today));
            Assert.Equal(1, svc.PlanAsync().GetAwaiter().GetResult());
            Assert.Equal(0, svc.PlanAsync().GetAwaiter().GetResult());   // Existing enthält den ersten
        }),

        ("Planung bei deaktivierten externen Erinnerungen ⇒ 0", () =>
        {
            var data = new FakeReminderData(Settings(enabled: false)) { Candidates = { Cand(Guid.NewGuid()) } };
            Assert.Equal(0, new ReminderPlanningService(data, new FixedClock(Today)).PlanAsync().GetAwaiter().GetResult());
        }),

        // ---- Sende-Service ----
        ("Senden: Normalfall verschickt und markiert als gesendet", () =>
        {
            var cid = Guid.NewGuid();
            var data = new FakeSendData { Settings = Settings(), Queued = { Q(cid) } };
            var mail = new CountingEmailSender();
            var report = new ReminderSendService(data, mail).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, report.Sent);
            Assert.Equal(1, mail.Count);
            Assert.Single(data.Sent);
        }),

        ("Senden: globaler Kill-Switch blockiert ALLES und markiert als blocked", () =>
        {
            var data = new FakeSendData { GlobalPaused = true, Settings = Settings(),
                Queued = { Q(Guid.NewGuid()), Q(Guid.NewGuid()) } };
            var mail = new CountingEmailSender();
            var report = new ReminderSendService(data, mail).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(2, report.Blocked);
            Assert.Equal(0, mail.Count);
            Assert.Equal(2, data.Blocked.Count);
        }),

        ("Senden: zwischenzeitlich widerrufener Consent blockiert genau diesen Kunden", () =>
        {
            var widerrufen = Guid.NewGuid();
            var ok = Guid.NewGuid();
            var data = new FakeSendData { Settings = Settings(),
                Queued = { Q(widerrufen), Q(ok) }, RevokedConsent = { widerrufen } };
            var report = new ReminderSendService(data, new CountingEmailSender()).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, report.Sent);
            Assert.Equal(1, report.Blocked);
        }),

        ("Senden: Testmodus leitet an Betriebsadresse um, Kunde bekommt NICHTS", () =>
        {
            var data = new FakeSendData { Settings = Settings(testMode: true), Queued = { Q(Guid.NewGuid()) } };
            var mail = new CountingEmailSender();
            var report = new ReminderSendService(data, mail).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, report.Redirected);
            Assert.Equal(1, mail.TestModeCount);
            Assert.Equal("betrieb@firma.de", data.Sent[0].Email);
        }),

        ("Senden: Tageslimit greift INNERHALB des Batches (200. blockiert, davor nicht)", () =>
        {
            var data = new FakeSendData { Settings = Settings(), AlreadySentToday = 198 };
            for (int i = 0; i < 5; i++) data.Queued.Add(Q(Guid.NewGuid()));   // 199, 200, dann Stopp
            var report = new ReminderSendService(data, new CountingEmailSender()).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(2, report.Sent);      // Mail 199 und 200
            Assert.Equal(3, report.Blocked);   // 201..203 über Limit
        }),

        ("Senden: auch Testmodus-Mails zählen gegen das Tageslimit (Massen-Fehlversand-Schutz)", () =>
        {
            // Sicherheitsdetail: im Testmodus gehen Mails an die Betriebsadresse — ohne
            // Mitzählen könnte ein Logikfehler tausende Mails ans Büro schicken. Setup:
            // Limit fast erreicht (198), 5 Testmodus-Mails → nur 2 dürfen durch (199,200).
            var data = new FakeSendData { Settings = Settings(testMode: true), AlreadySentToday = 198 };
            for (int i = 0; i < 5; i++) data.Queued.Add(Q(Guid.NewGuid()));
            var report = new ReminderSendService(data, new CountingEmailSender()).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(2, report.Redirected);   // 199, 200 im Testmodus
            Assert.Equal(3, report.Blocked);       // 201..203 über Limit — trotz Testmodus!
        }),

        ("Senden: externe Erinnerung ohne Kundenbezug wird blockiert (kein Consent prüfbar)", () =>
        {
            var data = new FakeSendData { Settings = Settings(),
                Queued = { new QueuedNotification(Guid.NewGuid(), TemplateCustomerReminder, null, "x@y.de", Guid.NewGuid()) } };
            var report = new ReminderSendService(data, new CountingEmailSender()).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, report.Blocked);
        }),
    };
}
