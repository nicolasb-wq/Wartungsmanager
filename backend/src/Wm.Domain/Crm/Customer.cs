using Wm.Domain.Common;

namespace Wm.Domain.Crm;

public class Customer : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public required string DisplayName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Street { get; set; }
    public string? PostalCode { get; set; }
    public string? City { get; set; }
    public bool EmailConsent { get; set; }
    /// <summary>Zeitstempel wird bei Consent-Änderung automatisch gesetzt (AP 3.1 Schritt 3).</summary>
    public DateTimeOffset? EmailConsentAt { get; set; }
    public string? Notes { get; set; }
    /// <summary>Soft-Delete; endgültige DSGVO-Anonymisierung ist ein separater Prozess (Phase 10).</summary>
    public DateTimeOffset? DeletedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public List<Property> Properties { get; set; } = [];
}
