using Wm.Domain.Messaging;
using static Wm.Domain.Messaging.ReminderPlanner;

namespace Wm.Tests;

public static class ReminderTests
{
    private static readonly Guid Org = Guid.NewGuid();
    private static OrgReminderSettings Settings(
        bool enabled = true, bool testMode = false, int leadDays = 14)
        => new(Org, enabled, testMode, "betrieb@firma.de", leadDays);

    private static ReminderCandidate Cand(
        DateOnly dueFrom, bool consent = true, string? email = "kunde@mail.de",
        Guid? taskId = null, Guid? customerId = null)
        => new(taskId ?? Guid.NewGuid(), dueFrom, customerId ?? Guid.NewGuid(), email, consent);

    private static readonly DateOnly Today = new(2026, 7, 7);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Planung: Aufgabe im Vorlauf-Fenster erzeugt genau eine Erinnerung", () =>
        {
            var r = PlanCustomerReminders(Settings(leadDays: 14),
                [Cand(new DateOnly(2026, 7, 15))], [], Today);
            Assert.Single(r);
        }),

        ("Planung: außerhalb des Fensters (zu früh / bereits fällig) ⇒ nichts", () =>
        {
            var zuFrüh = PlanCustomerReminders(Settings(leadDays: 14),
                [Cand(new DateOnly(2026, 8, 15))], [], Today);
            Assert.Empty(zuFrüh);
            var schonFällig = PlanCustomerReminders(Settings(leadDays: 14),
                [Cand(new DateOnly(2026, 7, 7))], [], Today);  // DueFrom == heute ⇒ Fenster vorbei
            Assert.Empty(schonFällig);
        }),

        ("Planung: Fenstergrenze exakt — Start inklusiv", () =>
        {
            var r = PlanCustomerReminders(Settings(leadDays: 14),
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
            var existing = new[] { new ExistingNotification(TemplateCustomerReminder, t1.TaskId, kunde) };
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

        ("SendGate: Batch-Limit — Mail Nr. 200 wird blockiert, Nr. 199 nicht", () =>
        {
            var ok = SendGate.Evaluate(false, Settings(), true, "kunde@mail.de", 199);
            Assert.Equal(SendGate.Verdict.Send, ok.Verdict);
            var blocked = SendGate.Evaluate(false, Settings(), true, "kunde@mail.de", 200);
            Assert.Equal(SendGate.Verdict.Blocked, blocked.Verdict);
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
