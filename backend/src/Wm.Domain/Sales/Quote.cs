using Wm.Domain.Common;

namespace Wm.Domain.Sales;

/// <summary>D1 (ADR-0060) — Status eines Angebots. Fluss: Entwurf → Gesendet →
/// Angenommen/Abgelehnt; Abgelehnt kann wieder aufgegriffen werden.</summary>
public enum QuoteStatus { Draft, Sent, Accepted, Rejected }

/// <summary>Angebot (Kopf). Geld liegt in den Positionen (Cent); Summen rechnet
/// <see cref="QuoteMath"/>. <see cref="TaxRatePercent"/>/<see cref="SmallBusiness"/> sind ein
/// SCHNAPPSCHUSS bei Erstellung — spätere Org-Änderungen lassen alte Angebote unberührt.</summary>
public class Quote : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid CustomerId { get; set; }
    public int Number { get; set; }
    public QuoteStatus Status { get; set; } = QuoteStatus.Draft;
    public int TaxRatePercent { get; set; }
    public bool SmallBusiness { get; set; }
    public string? Title { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<QuoteLine> Lines { get; set; } = [];
}

/// <summary>Angebotsposition: Beschreibung, Menge, Einzelpreis netto in Cent; optional aus
/// einem Mangel erzeugt (<see cref="SourceDefectId"/>).</summary>
public class QuoteLine : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid QuoteId { get; set; }
    public int Position { get; set; }
    public required string Description { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public int UnitPriceCents { get; set; }
    public Guid? SourceDefectId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Erlaubte Statuswechsel des Angebots (analog DefectStateMachine).</summary>
public static class QuoteStateMachine
{
    private static readonly IReadOnlyDictionary<QuoteStatus, QuoteStatus[]> Allowed =
        new Dictionary<QuoteStatus, QuoteStatus[]>
        {
            [QuoteStatus.Draft] = [QuoteStatus.Sent],
            [QuoteStatus.Sent] = [QuoteStatus.Accepted, QuoteStatus.Rejected, QuoteStatus.Draft],
            [QuoteStatus.Accepted] = [],                    // Endzustand (später → Rechnung, D2)
            [QuoteStatus.Rejected] = [QuoteStatus.Draft],   // wieder aufgreifen
        };

    public static bool CanTransition(QuoteStatus from, QuoteStatus to)
        => Allowed.TryGetValue(from, out var targets) && Array.IndexOf(targets, to) >= 0;

    public static void EnsureTransition(QuoteStatus from, QuoteStatus to)
    {
        if (from != to && !CanTransition(from, to))
            throw new InvalidQuoteTransitionException(from, to);
    }
}

public sealed class InvalidQuoteTransitionException(QuoteStatus from, QuoteStatus to)
    : Exception($"Statuswechsel von {from} nach {to} ist nicht erlaubt.")
{
    public QuoteStatus From { get; } = from;
    public QuoteStatus To { get; } = to;
}

/// <summary>Reine Geld-Rechnung (unit-getestet): alles in ganzzahligen Cent, kaufmännisch
/// gerundet. MwSt entfällt bei Kleinunternehmer (§19 UStG).</summary>
public static class QuoteMath
{
    /// <summary>Zeilensumme netto in Cent: Menge × Einzelpreis, kaufmännisch gerundet.</summary>
    public static long LineCents(decimal quantity, int unitPriceCents)
        => (long)Math.Round(quantity * unitPriceCents, MidpointRounding.AwayFromZero);

    public static long SubtotalCents(IEnumerable<(decimal Quantity, int UnitPriceCents)> lines)
        => lines.Sum(l => LineCents(l.Quantity, l.UnitPriceCents));

    /// <summary>MwSt-Betrag in Cent (0 bei Kleinunternehmer), kaufmännisch gerundet.</summary>
    public static long TaxCents(long subtotalCents, int taxRatePercent, bool smallBusiness)
        => smallBusiness
            ? 0
            : (long)Math.Round(subtotalCents * taxRatePercent / 100m, MidpointRounding.AwayFromZero);

    public static long GrossCents(long subtotalCents, int taxRatePercent, bool smallBusiness)
        => subtotalCents + TaxCents(subtotalCents, taxRatePercent, smallBusiness);
}
