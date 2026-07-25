using Wm.Domain.Common;

namespace Wm.Domain.Messaging;

/// <summary>
/// ADR-0052 (④b) — Nachricht im Büro↔Techniker-Verlauf (spiegelt Migration 030).
/// Richtung wird abgeleitet: <see cref="SenderUserId"/> == <see cref="TechnicianId"/>
/// ⇒ vom Techniker, sonst vom Büro. Der Lesestand liegt seit C1 (ADR-0056) PRO NUTZER
/// in <see cref="TechnicianMessageRead"/> (nicht mehr als globale read_at-Spalte hier).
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
}

/// <summary>
/// C1 (ADR-0056) — pro-Nutzer-Lesestand eines Verlaufs: bis wann hat <see cref="UserId"/>
/// den Verlauf des Technikers <see cref="TechnicianId"/> gelesen. Ungelesen für einen Leser
/// = Nachrichten des Verlaufs, die NICHT von ihm stammen und nach <see cref="LastReadAt"/>
/// liegen. Ersetzt die frühere globale read_at-Markierung (mehrere Büro-Nutzer je Verlauf).
/// </summary>
public class TechnicianMessageRead : ITenantEntity
{
    public Guid OrganizationId { get; set; }
    public Guid TechnicianId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset LastReadAt { get; set; }
}
