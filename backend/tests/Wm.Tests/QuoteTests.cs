using Wm.Domain.Sales;

namespace Wm.Tests;

/// <summary>D1 (ADR-0060) — Angebots-Rechnung (Cent, kaufmännisch) + Zustandsautomat, rein.</summary>
public static class QuoteTests
{
    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("QuoteMath: Zeilensumme = Menge × Einzelpreis, kaufmännisch gerundet", () =>
        {
            Assert.Equal(2500L, QuoteMath.LineCents(2.5m, 1000));    // 2,5 × 10,00 € = 25,00 €
            Assert.Equal(1250L, QuoteMath.LineCents(1m, 1250));
            Assert.Equal(1502L, QuoteMath.LineCents(1.5m, 1001));    // 1501,5 ⇒ 1502 (away-from-zero)
            Assert.Equal(0L, QuoteMath.LineCents(3m, 0));
        }),

        ("QuoteMath: Zwischensumme summiert die Zeilen", () =>
        {
            var lines = new (decimal, int)[] { (2m, 1000), (1m, 500), (0.5m, 300) };   // 2000 + 500 + 150
            Assert.Equal(2650L, QuoteMath.SubtotalCents(lines));
        }),

        ("QuoteMath: MwSt 19% (gerundet), 0 bei Kleinunternehmer; Brutto = Netto + MwSt", () =>
        {
            Assert.Equal(1900L, QuoteMath.TaxCents(10000, 19, false));   // 100,00 € × 19% = 19,00 €
            Assert.Equal(190L, QuoteMath.TaxCents(999, 19, false));      // 189,81 ⇒ 190
            Assert.Equal(0L, QuoteMath.TaxCents(10000, 19, true));       // Kleinunternehmer
            Assert.Equal(11900L, QuoteMath.GrossCents(10000, 19, false));
            Assert.Equal(10000L, QuoteMath.GrossCents(10000, 19, true)); // ohne MwSt = Netto
        }),

        ("QuoteStateMachine: erlaubte/verbotene Übergänge", () =>
        {
            Assert.True(QuoteStateMachine.CanTransition(QuoteStatus.Draft, QuoteStatus.Sent));
            Assert.True(QuoteStateMachine.CanTransition(QuoteStatus.Sent, QuoteStatus.Accepted));
            Assert.True(QuoteStateMachine.CanTransition(QuoteStatus.Sent, QuoteStatus.Rejected));
            Assert.True(QuoteStateMachine.CanTransition(QuoteStatus.Rejected, QuoteStatus.Draft));
            Assert.False(QuoteStateMachine.CanTransition(QuoteStatus.Draft, QuoteStatus.Accepted));  // Sprung
            Assert.False(QuoteStateMachine.CanTransition(QuoteStatus.Accepted, QuoteStatus.Draft));  // Endzustand
        }),

        ("QuoteStateMachine: EnsureTransition wirft bei unerlaubtem Sprung, no-op bei gleichem Status", () =>
        {
            Assert.Throws<InvalidQuoteTransitionException>(
                () => QuoteStateMachine.EnsureTransition(QuoteStatus.Draft, QuoteStatus.Accepted));
            QuoteStateMachine.EnsureTransition(QuoteStatus.Draft, QuoteStatus.Draft);   // gleich ⇒ ok
        }),
    };
}
