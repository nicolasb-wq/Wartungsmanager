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
    /// <summary>Simuliert einen Fehler in Phase 3 (Bestätigung NACH erfolgreichem Versand).</summary>
    public bool FailMarkSent;
    /// <summary>Statusspiegel wie in der DB ('queued'/'sending'/'sent'/'blocked'); fehlt ⇒ 'queued'.</summary>
    public Dictionary<Guid, string> Status = new();
    /// <summary>Spiegel von notification.claimed_at (Migration 063) — Grundlage des Wiederanlaufs.</summary>
    public Dictionary<Guid, DateTimeOffset> ClaimedAt = new();
    private string Stat(Guid id) => Status.TryGetValue(id, out var s) ? s : "queued";

    public Task<bool> IsGlobalSendPausedAsync(CancellationToken ct = default) => Task.FromResult(GlobalPaused);
    public Task<OrgReminderSettings> GetSettingsAsync(CancellationToken ct = default) => Task.FromResult(Settings);
    // Wie die DB: nur 'queued' Zeilen werden gezogen — 'sending' (zugestellt, unbestätigt) NICHT.
    public Task<IReadOnlyList<QueuedNotification>> GetQueuedExternalAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<QueuedNotification>>(Queued.Where(q => Stat(q.Id) == "queued").ToList());
    public Task<int> CountSentTodayAsync(CancellationToken ct = default) => Task.FromResult(AlreadySentToday);
    public Task<bool> HasValidConsentAsync(Guid customerId, CancellationToken ct = default)
        => Task.FromResult(!RevokedConsent.Contains(customerId));
    public Task<int> ReclaimStaleSendingAsync(TimeSpan olderThan, CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow - olderThan;
        int n = 0;
        foreach (var id in Status.Where(kv => kv.Value == "sending").Select(kv => kv.Key).ToList())
        {
            if (ClaimedAt.TryGetValue(id, out var at) && at >= cutoff) continue;   // läuft noch
            Status[id] = "queued"; ClaimedAt.Remove(id); n++;
        }
        return Task.FromResult(n);
    }
    public Task<bool> ClaimForSendAsync(Guid id, CancellationToken ct = default)
    {
        if (Stat(id) != "queued") return Task.FromResult(false);   // Rennen verloren / schon in Arbeit
        Status[id] = "sending"; ClaimedAt[id] = DateTimeOffset.UtcNow; return Task.FromResult(true);
    }
    public Task RequeueAsync(Guid id, CancellationToken ct = default)
    { if (Stat(id) == "sending") { Status[id] = "queued"; ClaimedAt.Remove(id); } return Task.CompletedTask; }
    public Task MarkSentAsync(Guid id, string email, CancellationToken ct = default)
    {
        if (FailMarkSent) throw new InvalidOperationException("Bestätigung fehlgeschlagen (simuliert).");
        Status[id] = "sent"; ClaimedAt.Remove(id); Sent.Add((id, email)); return Task.CompletedTask;
    }
    public Task MarkBlockedAsync(Guid id, string reason, CancellationToken ct = default)
    { Status[id] = "blocked"; Blocked.Add((id, reason)); return Task.CompletedTask; }
}

file sealed class CountingEmailSender : IEmailSender
{
    public int Count; public int TestModeCount; public readonly List<Guid?> TaskIds = [];
    public Task SendAsync(string to, string template, bool testModeBanner,
        Guid? relatedTaskId, CancellationToken ct = default)
    { Count++; if (testModeBanner) TestModeCount++; TaskIds.Add(relatedTaskId); return Task.CompletedTask; }
}

/// <summary>Versender, der für eine bestimmte (oder jede) Adresse scheitert — wie ein Mailserver,
/// der einen Empfänger ablehnt bzw. gar nicht erreichbar ist (Zweitprüfung Z-05).</summary>
file sealed class FailingEmailSender : IEmailSender
{
    /// <summary>null ⇒ jede Adresse scheitert.</summary>
    public string? FailFor;
    public int Attempts;
    public Task SendAsync(string to, string template, bool testModeBanner,
        Guid? relatedTaskId, CancellationToken ct = default)
    {
        Attempts++;
        if (FailFor is null || FailFor == to)
            throw new InvalidOperationException($"Empfänger {to} wurde abgelehnt.");
        return Task.CompletedTask;
    }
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

        ("Senden: Tageslimit greift INNERHALB des Batches (verschiebt statt terminal zu blockieren)", () =>
        {
            var data = new FakeSendData { Settings = Settings(), AlreadySentToday = 198 };
            for (int i = 0; i < 5; i++) data.Queued.Add(Q(Guid.NewGuid()));   // 199, 200, dann Stopp
            var report = new ReminderSendService(data, new CountingEmailSender()).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(2, report.Sent);        // Mail 199 und 200
            Assert.Equal(3, report.Deferred);    // 201..203 über Limit → auf Folgelauf verschoben
            Assert.Equal(0, report.Blocked);     // NICHT terminal blockiert
            // Kern des Prüfbefunds: die verschobenen Erinnerungen dürfen NICHT als 'blocked'
            // festgeschrieben werden — sonst legt der Planer sie (Dedup) nie neu an ⇒ dauerhaft weg.
            Assert.Empty(data.Blocked);
            Assert.Equal(5, report.Total);       // 2 gesendet + 3 verschoben, nichts verloren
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
            Assert.Equal(3, report.Deferred);      // 201..203 über Limit — verschoben, trotz Testmodus!
            Assert.Equal(0, report.Blocked);       // NICHT terminal blockiert
            Assert.Empty(data.Blocked);
        }),

        ("Senden: externe Erinnerung ohne Kundenbezug wird blockiert (kein Consent prüfbar)", () =>
        {
            var data = new FakeSendData { Settings = Settings(),
                Queued = { new QueuedNotification(Guid.NewGuid(), TemplateCustomerReminder, null, "x@y.de", Guid.NewGuid()) } };
            var report = new ReminderSendService(data, new CountingEmailSender()).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, report.Blocked);
        }),

        // ---- Zweitprüfung Etappe 1 (Z-05): Ausfall EINER Adresse darf den Batch nicht töten ----

        ("Senden: eine abgelehnte Adresse blockiert die übrigen Erinnerungen NICHT", () =>
        {
            // Der Befund: ohne Isolation riss die erste Ausnahme (typisch ein Tippfehler in der
            // Kunden-Mail ⇒ RecipientNotAccepted) den ganzen Batch ab. Alles dahinter blieb „queued"
            // — und weil die Reihenfolge stabil ist, blockierte dieselbe kaputte Adresse jede Nacht
            // erneut alles hinter sich (Head-of-Line-Blocking, dauerhaft).
            var data = new FakeSendData { Settings = Settings() };
            var kaputt = Q(Guid.NewGuid(), "kaputt@mail.de");
            data.Queued.Add(kaputt);
            data.Queued.Add(Q(Guid.NewGuid()));
            data.Queued.Add(Q(Guid.NewGuid()));

            var mail = new FailingEmailSender { FailFor = "kaputt@mail.de" };
            var report = new ReminderSendService(data, mail).SendAsync().GetAwaiter().GetResult();

            Assert.Equal(2, report.Sent);      // die beiden gesunden Adressen gehen raus
            Assert.Equal(1, report.Failed);    // die kaputte wird gezählt, nicht verschluckt
            Assert.Equal(3, report.Total);
            // Und sie wurde NICHT als gesendet festgeschrieben ⇒ nächster Lauf versucht erneut.
            Assert.False(data.Sent.Any(s => s.Id == kaputt.Id));
        }),

        // ---- Zweiphasiger Versand (claim → send → confirm): keine Dublette, kein Verlust ----

        ("Senden: schlägt die BESTÄTIGUNG nach erfolgtem Versand fehl, wird NICHT erneut gesendet", () =>
        {
            // Der Kernbefund: bisher blieb die Zeile bei einem Fehler NACH dem Versand 'queued'
            // und der nächste Lauf schickte dieselbe Mail erneut (Dublette). Jetzt steht sie auf
            // 'sending' (zugestellt, unbestätigt) und wird nie wieder gezogen.
            var cid = Guid.NewGuid();
            var data = new FakeSendData { Settings = Settings(), Queued = { Q(cid) }, FailMarkSent = true };
            var mail = new CountingEmailSender();
            var svc = new ReminderSendService(data, mail);

            var r1 = svc.SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, mail.Count);   // genau einmal gesendet
            Assert.Equal(1, r1.Sent);      // als gesendet gezählt (die Mail IST raus)

            // Zweiter Lauf (Bestätigung ginge jetzt durch): die Mail darf NICHT ein zweites Mal raus.
            data.FailMarkSent = false;
            var r2 = svc.SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, mail.Count);   // IMMER NOCH einmal — keine Dublette
            Assert.Equal(0, r2.Sent);      // nichts mehr offen
        }),

        ("Senden: ein ABGESTÜRZTER Vorlauf ('sending' hängengeblieben) verliert die Erinnerung NICHT", () =>
        {
            // Regression zum zweiphasigen Versand: Stirbt der Prozess zwischen Beanspruchung und
            // Bestätigung, blieb die Zeile für IMMER auf 'sending' — die Sende-Abfrage zieht nur
            // 'queued' und der Planer legt sie wegen Dedup nie neu an ⇒ stiller Totalverlust.
            // Der Wiederanlauf holt sie nach Ablauf der Frist zurück und stellt sie zu.
            var q = Q(Guid.NewGuid());
            var data = new FakeSendData { Settings = Settings(), Queued = { q } };
            // Zustand nach dem Absturz: beansprucht, Beanspruchung liegt lange zurück.
            data.Status[q.Id] = "sending";
            data.ClaimedAt[q.Id] = DateTimeOffset.UtcNow.AddHours(-2);

            var mail = new CountingEmailSender();
            var report = new ReminderSendService(data, mail).SendAsync().GetAwaiter().GetResult();

            Assert.Equal(1, mail.Count);            // zugestellt statt verloren
            Assert.Equal(1, report.Sent);
            Assert.Equal("sent", data.Status[q.Id]);
        }),

        ("Senden: ein GERADE laufender paralleler Versand wird nicht zurückgeholt (keine Dublette)", () =>
        {
            // Gegenprobe zur Frist: Eine frisch beanspruchte Zeile gehört einem parallel laufenden
            // Versand. Der Wiederanlauf darf sie NICHT anfassen, sonst ginge dieselbe Mail zweimal raus.
            var q = Q(Guid.NewGuid());
            var data = new FakeSendData { Settings = Settings(), Queued = { q } };
            data.Status[q.Id] = "sending";
            data.ClaimedAt[q.Id] = DateTimeOffset.UtcNow;   // läuft JETZT

            var mail = new CountingEmailSender();
            var report = new ReminderSendService(data, mail).SendAsync().GetAwaiter().GetResult();

            Assert.Equal(0, mail.Count);               // nichts gesendet
            Assert.Equal(0, report.Sent);
            Assert.Equal("sending", data.Status[q.Id]);   // bleibt beim anderen Lauf
        }),

        ("Senden: schlägt der VERSAND fehl, wird die Erinnerung erneut eingereiht (kein Verlust)", () =>
        {
            // Gegenprobe: geht die Mail NICHT raus, muss die Zeile zurück auf 'queued' und ein
            // späterer Lauf stellt sie zu — der zweiphasige Versand darf nichts verschlucken.
            var cid = Guid.NewGuid();
            var data = new FakeSendData { Settings = Settings(), Queued = { Q(cid) } };
            var r1 = new ReminderSendService(data, new FailingEmailSender()).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, r1.Failed);
            Assert.Empty(data.Sent);

            var mail2 = new CountingEmailSender();
            var r2 = new ReminderSendService(data, mail2).SendAsync().GetAwaiter().GetResult();
            Assert.Equal(1, mail2.Count);   // beim zweiten Lauf zugestellt
            Assert.Equal(1, r2.Sent);
        }),

        ("Senden: bei dauerhaftem Transportausfall bricht der Lauf nach 5 Fehlern ab", () =>
        {
            // Gegenstück zur Isolation: ist der Mailserver ganz weg, wäre es Unsinn, 40 Erinnerungen
            // einzeln gegen eine tote Verbindung laufen zu lassen (je bis zum SMTP-Timeout).
            var data = new FakeSendData { Settings = Settings() };
            for (int i = 0; i < 20; i++) data.Queued.Add(Q(Guid.NewGuid()));

            var mail = new FailingEmailSender();   // scheitert bei JEDER Adresse
            var report = new ReminderSendService(data, mail).SendAsync().GetAwaiter().GetResult();

            Assert.Equal(0, report.Sent);
            Assert.Equal(5, report.Failed);   // nach fünf Fehlern hintereinander ist Schluss
            Assert.Equal(5, mail.Attempts);
        }),
    };
}
