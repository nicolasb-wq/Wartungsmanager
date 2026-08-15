using Wm.Domain.Messaging;
using static Wm.Domain.Messaging.ReminderPlanner;

namespace Wm.Tests;

public static class ReminderTests
{
    private static readonly Guid Org = Guid.NewGuid();
    private static OrgReminderSettings Settings(
        bool enabled = true, bool testMode = false, IReadOnlyList<int>? leadDays = null)
        => new(Org, enabled, testMode, "betrieb@firma.de", leadDays ?? [14]);

    private static ReminderCandidate Cand(
        DateOnly dueFrom, bool consent = true, string? email = "kunde@mail.de",
        Guid? taskId = null, Guid? customerId = null)
        => new(taskId ?? Guid.NewGuid(), dueFrom, customerId ?? Guid.NewGuid(), email, consent);

    private static readonly DateOnly Today = new(2026, 7, 7);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Planung: Aufgabe im Vorlauf-Fenster erzeugt genau eine Erinnerung", () =>
        {
            var r = PlanCustomerReminders(Settings(leadDays: [14]),
                [Cand(new DateOnly(2026, 7, 15))], [], Today);
            Assert.Single(r);
        }),

        ("Planung: außerhalb des Fensters (zu früh / bereits fällig) ⇒ nichts", () =>
        {
            var zuFrüh = PlanCustomerReminders(Settings(leadDays: [14]),
                [Cand(new DateOnly(2026, 8, 15))], [], Today);
            Assert.Empty(zuFrüh);
            var schonFällig = PlanCustomerReminders(Settings(leadDays: [14]),
                [Cand(new DateOnly(2026, 7, 7))], [], Today);  // DueFrom == heute ⇒ Fenster vorbei
            Assert.Empty(schonFällig);
        }),

        ("Planung: Fenstergrenze exakt — Start inklusiv", () =>
        {
            var r = PlanCustomerReminders(Settings(leadDays: [14]),
                [Cand(new DateOnly(2026, 7, 21))], [], Today);   // heute = DueFrom − 14
            Assert.Single(r);
        }),

        ("Planung: ohne Consent oder ohne E-Mail ⇒ nichts (Prüfung Schicht 1)", () =>
        {
            var r = PlanCustomerReminders(Settings(),
                [Cand(new DateOnly(2026, 7, 15), consent: false),
                 Cand(new DateOnly(2026, 7, 15), email: null)], [], Today);
            Assert.Empty(r);
        }),

        ("Planung: Org-Schalter aus ⇒ nichts, egal wie viele Kandidaten", () =>
        {
            var r = PlanCustomerReminders(Settings(enabled: false),
                [Cand(new DateOnly(2026, 7, 15)), Cand(new DateOnly(2026, 7, 10))], [], Today);
            Assert.Empty(r);
        }),

        ("Idempotenz (AP 6.2 DoD): zweiter Planungslauf mit Ergebnis des ersten ⇒ leer", () =>
        {
            var cands = new[] { Cand(new DateOnly(2026, 7, 15)), Cand(new DateOnly(2026, 7, 12)) };
            var first = PlanCustomerReminders(Settings(), cands, [], Today);
            Assert.Equal(2, first.Count);
            var existing = first
                .Select(n => new ExistingNotification(n.Template, n.TaskId, n.CustomerId))
                .ToArray();
            var second = PlanCustomerReminders(Settings(), cands, existing, Today);
            Assert.Empty(second);
        }),

        ("Dedup greift pro (Template, Task, Kunde) — andere Task desselben Kunden bleibt erlaubt", () =>
        {
            var kunde = Guid.NewGuid();
            var t1 = Cand(new DateOnly(2026, 7, 15), customerId: kunde);
            var t2 = Cand(new DateOnly(2026, 7, 18), customerId: kunde);
            var existing = new[] { new ExistingNotification(ReminderTemplate(14), t1.TaskId, kunde) };
            var r = PlanCustomerReminders(Settings(), [t1, t2], existing, Today);
            Assert.Single(r);
            Assert.Equal(t2.TaskId, r[0].TaskId);
        }),

        ("Review-Befund 2: identischer Kandidat doppelt im SELBEN Lauf ⇒ nur EINE Erinnerung", () =>
        {
            var c = Cand(new DateOnly(2026, 7, 15));
            var r = PlanCustomerReminders(Settings(), [c, c], [], Today);
            Assert.Single(r);
        }),

        // ---------------- Staffel-Erinnerungen (ADR-0048) ----------------
        ("Staffel 7/2/1: an DueFrom−7 kommt genau die 7-Tage-Stufe (keine Bündelung)", () =>
        {
            var due = Today.AddDays(7);   // heute = DueFrom − 7
            var r = PlanCustomerReminders(Settings(leadDays: [7, 2, 1]), [Cand(due)], [], Today);
            Assert.Single(r);
            Assert.Equal(ReminderTemplate(7), r[0].Template);
        }),

        ("Staffel 7/2/1: an DueFrom−1 kommt NUR die 1-Tag-Stufe (frühere Fenster vorbei)", () =>
        {
            var due = Today.AddDays(1);   // heute = DueFrom − 1
            var r = PlanCustomerReminders(Settings(leadDays: [7, 2, 1]), [Cand(due)], [], Today);
            Assert.Single(r);
            Assert.Equal(ReminderTemplate(1), r[0].Template);
        }),

        ("Staffel: über die Zeit alle drei Stufen — je eigener Dedup-Eintrag, keine Doppelung", () =>
        {
            var settings = Settings(leadDays: [7, 2, 1]);
            var c = Cand(new DateOnly(2026, 7, 20));   // DueFrom
            var sent = new List<ExistingNotification>();
            // Tag −7, −2, −1: jeweils genau eine NEUE Stufe; die Alt-Stufen bleiben dedupt.
            foreach (var (tag, stufe) in new[] { (13, 7), (18, 2), (19, 1) })
            {
                var heute = new DateOnly(2026, 7, tag);
                var r = PlanCustomerReminders(settings, [c], sent, heute);
                Assert.Single(r);
                Assert.Equal(ReminderTemplate(stufe), r[0].Template);
                sent.Add(new ExistingNotification(r[0].Template, r[0].TaskId, r[0].CustomerId));
                // Zweiter Lauf am selben Tag ⇒ nichts Neues (Dedup je Stufe).
                Assert.Empty(PlanCustomerReminders(settings, [c], sent, heute));
            }
            Assert.Equal(3, sent.Count);
        }),

        // ---------------- SendGate ----------------
        ("SendGate: globaler Kill-Switch blockiert ALLES — auch bei aktivem Org-Schalter", () =>
        {
            var g = SendGate.Evaluate(true, Settings(), true, "kunde@mail.de", 0);
            Assert.Equal(SendGate.Verdict.Blocked, g.Verdict);
        }),

        ("SendGate: Consent zwischen Planen und Senden widerrufen ⇒ blockiert (Zweitprüfung)", () =>
        {
            var g = SendGate.Evaluate(false, Settings(), false, "kunde@mail.de", 0);
            Assert.Equal(SendGate.Verdict.Blocked, g.Verdict);
        }),

        ("SendGate: Tageslimit — Mail Nr. 200 wird VERSCHOBEN (nicht terminal blockiert), Nr. 199 nicht", () =>
        {
            var ok = SendGate.Evaluate(false, Settings(), true, "kunde@mail.de", 199);
            Assert.Equal(SendGate.Verdict.Send, ok.Verdict);
            // Tageslimit ist transient (Tages-Deckel), nicht terminal: Deferred, nicht Blocked.
            // Sonst gingen die Erinnerungen jenseits des Limits dauerhaft verloren (Dedup).
            var deferred = SendGate.Evaluate(false, Settings(), true, "kunde@mail.de", 200);
            Assert.Equal(SendGate.Verdict.Deferred, deferred.Verdict);
        }),

        ("SendGate: Testmodus leitet an Betriebsadresse um (Kunde bekommt NICHTS)", () =>
        {
            var g = SendGate.Evaluate(false, Settings(testMode: true), true, "kunde@mail.de", 0);
            Assert.Equal(SendGate.Verdict.RedirectTestMode, g.Verdict);
            Assert.Equal("betrieb@firma.de", g.RecipientEmail);
        }),

        ("SendGate: Normalfall sendet an den Kunden", () =>
        {
            var g = SendGate.Evaluate(false, Settings(), true, "kunde@mail.de", 5);
            Assert.Equal(SendGate.Verdict.Send, g.Verdict);
            Assert.Equal("kunde@mail.de", g.RecipientEmail);
        }),
    };
}
