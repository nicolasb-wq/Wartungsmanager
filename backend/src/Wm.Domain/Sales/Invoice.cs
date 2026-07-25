using Wm.Domain.Common;

namespace Wm.Domain.Sales;

/// <summary>D2 (ADR-0063) — Status einer Rechnung. Fluss: Entwurf → Gestellt →
/// Bezahlt; Storniert für Fehlausstellungen (aus Entwurf oder Gestellt).</summary>
public enum InvoiceStatus { Draft, Issued, Paid, Cancelled }

/// <summary>Rechnung (Kopf). Geld liegt in den Positionen (Cent); Summen rechnet
/// <see cref="QuoteMath"/> (dieselbe Geld-Mathematik wie beim Angebot).
/// <see cref="TaxRatePercent"/>/<see cref="SmallBusiness"/>/<see cref="PaymentTermDays"/> sind ein
/// SCHNAPPSCHUSS bei Erstellung. <see cref="Number"/> ist erst ab „Gestellt" gesetzt
/// (fortlaufend, lückenlos); <see cref="IssuedOn"/>/<see cref="DueOn"/> ebenfalls; <see cref="PaidOn"/>
/// bei „Bezahlt".</summary>
public class Invoice : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid CustomerId { get; set; }
    public int? Number { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public int TaxRatePercent { get; set; }
    public bool SmallBusiness { get; set; }
    public int PaymentTermDays { get; set; } = 14;
    public string? Title { get; set; }
    public string? Notes { get; set; }
    public Guid? SourceQuoteId { get; set; }
    public DateOnly? IssuedOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public DateOnly? PaidOn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<InvoiceLine> Lines { get; set; } = [];
}

/// <summary>Rechnungsposition: Beschreibung, Menge, Einzelpreis netto in Cent.</summary>
public class InvoiceLine : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid InvoiceId { get; set; }
    public int Position { get; set; }
    public required string Description { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public int UnitPriceCents { get; set; }
    /// <summary>D3b (ADR-0067): aus einem Lagerartikel erzeugt ⇒ Abgang beim Stellen (Migration 038).</summary>
    public Guid? SourceMaterialId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Erlaubte Statuswechsel der Rechnung.</summary>
public static class InvoiceStateMachine
{
    private static readonly IReadOnlyDictionary<InvoiceStatus, InvoiceStatus[]> Allowed =
        new Dictionary<InvoiceStatus, InvoiceStatus[]>
        {
            [InvoiceStatus.Draft] = [InvoiceStatus.Issued, InvoiceStatus.Cancelled],
            [InvoiceStatus.Issued] = [InvoiceStatus.Paid, InvoiceStatus.Cancelled],
            [InvoiceStatus.Paid] = [],                       // Endzustand
            [InvoiceStatus.Cancelled] = [],                  // Endzustand
        };

    public static bool CanTransition(InvoiceStatus from, InvoiceStatus to)
        => Allowed.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;

    public static void EnsureTransition(InvoiceStatus from, InvoiceStatus to)
    {
        if (from != to && !CanTransition(from, to))
            throw new InvalidInvoiceTransitionException(from, to);
    }
}

public sealed class InvalidInvoiceTransitionException(InvoiceStatus from, InvoiceStatus to)
    : Exception($"Statuswechsel von {from} nach {to} ist nicht erlaubt.")
{
    public InvoiceStatus From { get; } = from;
    public InvoiceStatus To { get; } = to;
}
