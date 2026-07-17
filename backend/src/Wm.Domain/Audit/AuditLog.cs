using Wm.Domain.Common;

namespace Wm.Domain.Audit;

/// <summary>
/// Aktivitäts-/Revisionsprotokoll (Migration 001/018). Append-only: die App darf
/// anfügen und lesen, NIE ändern/löschen (RLS ohne UPDATE/DELETE-Policy + Grants).
/// `action` ist ein semantischer Code ('org.settings_changed', 'user.role_changed',
/// 'protocol.completed'), `summary` der deutsche Klartext fürs Admin-Protokoll.
/// Die DB-Spalte `diff` (jsonb) bleibt bewusst ungemappt (optional, später).
/// </summary>
public class AuditLog : ITenantEntity
{
    public long Id { get; set; }
    public Guid OrganizationId { get; set; }
    /// <summary>Handelnde Person; null bei System-/Job-Aktionen ohne HTTP-Kontext.</summary>
    public Guid? UserId { get; set; }
    public required string Entity { get; set; }
    public required string EntityId { get; set; }
    public required string Action { get; set; }
    public string Summary { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
