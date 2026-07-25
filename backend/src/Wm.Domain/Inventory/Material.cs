using Wm.Domain.Common;

namespace Wm.Domain.Inventory;

/// <summary>D3 (ADR-0066) — Grund einer Bestandsbewegung: Zugang (Lieferung),
/// Abgang (Entnahme), Korrektur (Inventur/Zählfehler).</summary>
public enum MovementReason { Purchase, Consumption, Correction }

/// <summary>Lagerartikel. <see cref="Stock"/> ist der fortgeschriebene aktuelle Bestand
/// (über <see cref="MaterialMovement"/> geändert). Geld in ganzzahligen Cent, Mengen als
/// decimal (Teilmengen möglich). Nicht gelöscht, sondern <see cref="Active"/>=false
/// (ausgemustert) — Bewegungen verweisen dauerhaft auf den Artikel.</summary>
public class Material : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public required string Name { get; set; }
    public string Unit { get; set; } = "Stk";
    public decimal Stock { get; set; }
    public decimal MinStock { get; set; }
    public int PurchasePriceCents { get; set; }
    public int SalePriceCents { get; set; }
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Unter Mindestbestand ⇒ nachbestellen (nur bei aktiven Artikeln relevant).</summary>
    public bool IsLow => Active && Stock < MinStock;
}

/// <summary>Bestandsbewegung (append-only Historie). <see cref="Delta"/> positiv = Zugang,
/// negativ = Abgang.</summary>
public class MaterialMovement : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid MaterialId { get; set; }
    public decimal Delta { get; set; }
    public MovementReason Reason { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
