using Wm.Domain.Common;

namespace Wm.Domain.Identity;

/// <summary>
/// B5: Rotations-Journal für Refresh-Tokens — spiegelt db/migrations/011_auth.sql.
/// Es wird NIE der Token selbst gespeichert, nur sein SHA-256-Hash. Rotation:
/// Jeder /auth/refresh widerruft den alten Eintrag (RevokedAt) und legt einen
/// neuen an; ein bereits widerrufener Token, der erneut auftaucht, ist ein
/// Diebstahl-Signal (ADR-0007) — dann werden ALLE Tokens des Users widerrufen.
/// </summary>
public class RefreshToken : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}
