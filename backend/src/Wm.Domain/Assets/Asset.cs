using Wm.Domain.Common;

namespace Wm.Domain.Assets;

/// <summary>Katalogeintrag. OrganizationId == null ⇒ System-Katalog (RLS-Sonderpolicy!).</summary>
public class AssetCategory
{
    public Guid Id { get; set; }
    public Guid? OrganizationId { get; set; }
    public required string Name { get; set; }
    public int DefaultIntervalMonths { get; set; } = 12;
    /// <summary>Standard-Checkliste dieser Kategorie (Migration 006) — Basis beim Protokollstart.</summary>
    public Guid? DefaultChecklistTemplateId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class Asset : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid PropertyId { get; set; }
    public Guid? RoomId { get; set; }
    public Guid? AssetCategoryId { get; set; }
    public required string Label { get; set; }
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public DateOnly? InstalledOn { get; set; }
    public Guid QrToken { get; set; }   // Nutzung: V1.1, Token ab Tag 1 (AP 3.3)
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Offline-Schreiben (ADR-0023): Zeilen-Zeitstempel, im App-Code bei
    /// jedem Update gesetzt. LWW-Tiebreak beim feldweisen Merge + Löschkonflikt-Basis.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
    /// <summary>Tombstone (ADR-0023): Soft-Delete wie Customer. Reads blenden ≠ null aus;
    /// die Zeile bleibt für Referenzen (Wartungsplan/Protokoll) erhalten.</summary>
    public DateTimeOffset? DeletedAt { get; set; }
}
