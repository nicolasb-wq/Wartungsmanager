namespace Wm.Infrastructure.Repositories;

/// <summary>
/// DSGVO-Auskunft (Art. 15, ADR-0029): der vollständige personenbezogene Datenbestand
/// EINES Kunden als serialisierbarer Graph. Read-only-Gegenstück zur Anonymisierung
/// (ADR-0025) — deckt dieselbe Kette ab (Kunde→Objekt→Anlage→Wartungshistorie) plus
/// das Versandjournal. Wird von CustomerRepository.ExportAsync in EINER org-gescopeten
/// Transaktion (RLS) zusammengestellt und vom Endpoint als JSON ausgeliefert.
/// </summary>
public sealed record CustomerExport(
    DateTimeOffset ExportedAt,
    ExportCustomer Customer,
    IReadOnlyList<ExportProperty> Properties,
    IReadOnlyList<ExportProtocol> MaintenanceHistory,
    IReadOnlyList<ExportNotification> Notifications);

public sealed record ExportCustomer(
    Guid Id, string DisplayName, string? Email, string? Phone,
    string? Street, string? PostalCode, string? City, string? Notes,
    bool EmailConsent, DateTimeOffset? EmailConsentAt,
    DateTimeOffset CreatedAt, DateTimeOffset? DeletedAt);

public sealed record ExportProperty(
    Guid Id, string Label, string? Street, string? PostalCode, string? City,
    string? AccessNotes, double? Lat, double? Lon, DateTimeOffset CreatedAt,
    IReadOnlyList<ExportAsset> Assets);

public sealed record ExportAsset(
    Guid Id, string Label, string? Manufacturer, string? Model,
    string? SerialNumber, DateOnly? InstalledOn, DateTimeOffset? DeletedAt);

public sealed record ExportProtocol(
    Guid Id, string Status, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt,
    string? SignerName, bool HasSignature, bool CustomerAbsent,
    string? AssetLabel, IReadOnlyList<ExportProtocolItem> Items);

public sealed record ExportProtocolItem(
    int Position, string Label, string? Result, decimal? MeasuredValue, string? Unit,
    string? Note, string? DefectDescription, int PhotoCount);

public sealed record ExportNotification(
    Guid Id, string Template, string RecipientEmail, bool IsExternal,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset? SentAt);
