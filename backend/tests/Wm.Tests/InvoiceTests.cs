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
    };
}
