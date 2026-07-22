using Wm.Domain.Common;

namespace Wm.Domain.Messaging;

/// <summary>
/// ADR-0052 (④b) — Nachricht im Büro↔Techniker-Verlauf (spiegelt Migration 030).
/// Richtung wird abgeleitet: <see cref="SenderUserId"/> == <see cref="TechnicianId"/>
/// ⇒ vom Techniker, sonst vom Büro. <see cref="ReadAt"/> = von der Gegenseite gelesen.
/// </summary>
public class TechnicianMessage : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid TechnicianId { get; set; }
    public Guid SenderUserId { get; set; }
    public required string Body { get; set; }
    public Guid? RelatedTaskId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}
