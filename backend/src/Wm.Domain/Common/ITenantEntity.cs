namespace Wm.Domain.Common;

/// <summary>
/// Marker für alle Mandanten-Entities. Lebt in der Domäne (nicht Infrastructure),
/// damit Entities keine Aufwärts-Abhängigkeit brauchen. Infrastructure nutzt den
/// Marker für Global Query Filter + automatisches Setzen der OrganizationId.
/// </summary>
public interface ITenantEntity
{
    Guid OrganizationId { get; set; }
}
