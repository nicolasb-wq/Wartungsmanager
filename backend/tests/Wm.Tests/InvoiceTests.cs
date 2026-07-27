using Wm.Domain.Sales;

namespace Wm.Tests;

/// <summary>D2 (ADR-0063) — Rechnungs-Zustandsautomat (rein). Geld nutzt dieselbe
/// QuoteMath wie das Angebot (dort getestet), daher hier nur der Statusfluss.</summary>
public static class InvoiceTests
{
    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("InvoiceStateMachine: erlaubte Übergänge (Entwurf→Gestellt→Bezahlt, Storno aus Entwurf/Gestellt)", () =>
        {
            Assert.True(InvoiceStateMachine.CanTransition(InvoiceStatus.Draft, InvoiceStatus.Issued));
            Assert.True(InvoiceStateMachine.CanTransition(InvoiceStatus.Draft, InvoiceStatus.Cancelled));
            Assert.True(InvoiceStateMachine.CanTransition(InvoiceStatus.Issued, InvoiceStatus.Paid));
            Assert.True(InvoiceStateMachine.CanTransition(InvoiceStatus.Issued, InvoiceStatus.Cancelled));
        }),

        ("InvoiceStateMachine: verbotene Übergänge (Sprung/Endzustände)", () =>
        {
            Assert.False(InvoiceStateMachine.CanTransition(InvoiceStatus.Draft, InvoiceStatus.Paid));   // Sprung
            Assert.False(InvoiceStateMachine.CanTransition(InvoiceStatus.Paid, InvoiceStatus.Cancelled));
            Assert.False(InvoiceStateMachine.CanTransition(InvoiceStatus.Paid, InvoiceStatus.Draft));
            Assert.False(InvoiceStateMachine.CanTransition(InvoiceStatus.Cancelled, InvoiceStatus.Draft));
        }),

        ("InvoiceStateMachine: EnsureTransition wirft bei unerlaubtem Sprung, no-op bei gleichem Status", () =>
        {
            Assert.Throws<InvalidInvoiceTransitionException>(
                () => InvoiceStateMachine.EnsureTransition(InvoiceStatus.Draft, InvoiceStatus.Paid));
            InvoiceStateMachine.EnsureTransition(InvoiceStatus.Issued, InvoiceStatus.Issued);   // gleich ⇒ ok
        }),

        // Mahnwesen (ADR-0070) — reine Mahn-Mathematik/Benennung.
        ("Dunning.NextLevel: eskaliert Schritt für Schritt und deckelt bei der 2. Mahnung (3)", () =>
        {
            Assert.Equal(1, Dunning.NextLevel(0));   // → Zahlungserinnerung
            Assert.Equal(2, Dunning.NextLevel(1));   // → 1. Mahnung
            Assert.Equal(3, Dunning.NextLevel(2));   // → 2. Mahnung
            Assert.Equal(3, Dunning.NextLevel(3));   // gedeckelt
            Assert.Equal(1, Dunning.NextLevel(-5));  // defensiv: negativ ⇒ Stufe 1
        }),

        ("Dunning.FeeCents: Zahlungserinnerung frei, danach je Stufe eine Gebühr", () =>
        {
            Assert.Equal(0, Dunning.FeeCents(0, 500));
            Assert.Equal(0, Dunning.FeeCents(1, 500));   // Zahlungserinnerung gebührenfrei
            Assert.Equal(500, Dunning.FeeCents(2, 500));   // 1. Mahnung 1×
            Assert.Equal(1000, Dunning.FeeCents(3, 500));   // 2. Mahnung 2×
            Assert.Equal(0, Dunning.FeeCents(3, 0));   // gebührenfrei mahnender Betrieb
            Assert.Equal(0, Dunning.FeeCents(2, -10));   // defensiv: negative Gebühr ⇒ 0
        }),

        ("Dunning.StageLabel: benennt die Mahnstufen", () =>
        {
            Assert.Equal("—", Dunning.StageLabel(0));
            Assert.Equal("Zahlungserinnerung", Dunning.StageLabel(1));
            Assert.Equal("1. Mahnung", Dunning.StageLabel(2));
            Assert.Equal("2. Mahnung", Dunning.StageLabel(3));
        }),

        ("ReminderText.Build: Stufe, Beträge und Betriebsname stehen im Standardtext (Sammel-Mahnung)", () =>
        {
            // paidCents=0 ⇒ Gesamt = 47600 + 500 = 48100 (481,00 €).
            var (subject, body) = ReminderText.Build("Muster GmbH", 7, 2, 47600, 500, 0, new DateOnly(2026, 7, 10));
            Assert.True(subject.Contains("1. Mahnung"), "Betreff nennt die Stufe");
            Assert.True(subject.Contains("Nr. 7"), "Betreff nennt die Rechnungsnummer");
            Assert.True(body.Contains("476,00 €"), "Rechnungsbetrag");
            Assert.True(body.Contains("5,00 €"), "Mahngebühr");
            Assert.True(body.Contains("481,00 €"), "Gesamtbetrag");
            Assert.True(body.Contains("10.07.2026"), "Fälligkeitsdatum");
            Assert.True(body.Contains("Muster GmbH"), "Betriebsname im Gruß");
            Assert.False(body.Contains("Bereits gezahlt"), "ohne Teilzahlung keine Gezahlt-Zeile");
        }),

        ("ReminderText.Build (Z2-6): Teilzahlung wird abgezogen — nicht der volle Bruttobetrag gemahnt", () =>
        {
            // 1.190,00 € Rechnung + 5,00 € Gebühr, 1.000,00 € Anzahlung ⇒ OFFEN 195,00 €.
            var (_, body) = ReminderText.Build("Muster GmbH", 8, 2, 119000, 500, 100000, new DateOnly(2026, 7, 10));
            Assert.True(body.Contains("1.190,00 €"), "Rechnungsbetrag = voller Bruttobetrag");
            Assert.True(body.Contains("Bereits gezahlt: −1.000,00 €"), "Teilzahlung sichtbar abgezogen");
            Assert.True(body.Contains("Zu zahlender Gesamtbetrag: 195,00 €"), "offener Rest, NICHT 1.195,00 €");
            Assert.False(body.Contains("1.195,00 €"), "der volle Betrag darf NICHT als Forderung erscheinen");
        }),

        ("ReminderText.Build: Zahlungserinnerung nennt keine Mahngebühr", () =>
        {
            var (_, body) = ReminderText.Build("", 3, 1, 10000, 0, 0, null);
            Assert.False(body.Contains("Mahngebühr"), "keine Gebühr in der Zahlungserinnerung");
            Assert.True(body.Contains("100,00 €"), "Rechnungsbetrag");
        }),

        // Zahlungen (ADR-0071) — reine Zahlungs-Mathematik.
        ("InvoicePayments.PaidCents: summiert die Zahlungen (long, kein Überlauf)", () =>
        {
            Assert.Equal(0, InvoicePayments.PaidCents([]));
            Assert.Equal(15000, InvoicePayments.PaidCents([10000, 5000]));
        }),

        ("InvoicePayments.OpenCents: Forderung − bezahlt, nie negativ", () =>
        {
            Assert.Equal(47600, InvoicePayments.OpenCents(47600, 0));
            Assert.Equal(27600, InvoicePayments.OpenCents(47600, 20000));   // Teilzahlung
            Assert.Equal(0, InvoicePayments.OpenCents(47600, 47600));       // voll
            Assert.Equal(0, InvoicePayments.OpenCents(47600, 50000));       // Überzahlung ⇒ 0
        }),

        ("InvoicePayments.IsFullyPaid: gedeckt ⇒ true (auch Überzahlung), sonst false", () =>
        {
            Assert.False(InvoicePayments.IsFullyPaid(47600, 0));
            Assert.False(InvoicePayments.IsFullyPaid(47600, 47599));
            Assert.True(InvoicePayments.IsFullyPaid(47600, 47600));
            Assert.True(InvoicePayments.IsFullyPaid(47600, 60000));
            Assert.False(InvoicePayments.IsFullyPaid(0, 0));                // nichts zu zahlen ⇒ nicht „bezahlt"
        }),
    };
}
