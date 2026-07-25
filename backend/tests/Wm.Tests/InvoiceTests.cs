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
