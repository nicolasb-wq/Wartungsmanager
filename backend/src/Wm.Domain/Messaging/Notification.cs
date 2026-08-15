using Wm.Domain.Common;

namespace Wm.Domain.Messaging;

/// <summary>Versandjournal — spiegelt db/migrations/005_notifications.sql.</summary>
public enum NotificationStatus { Queued, Sending, Sent, Delivered, Bounced, Failed, Blocked }

public class Notification : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public required string Template { get; set; }
    public Guid? RelatedTaskId { get; set; }
    public Guid? RecipientCustomerId { get; set; }
    public required string RecipientEmail { get; set; }
    public bool IsExternal { get; set; }
    public NotificationStatus Status { get; set; } = NotificationStatus.Queued;
    public string? StatusDetail { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    /// <summary>Migration 063 — Zeitpunkt der Beanspruchung für den Versand ('sending'). Nur
    /// gesetzt, solange ein Versand läuft; danach wieder null. Grundlage des Wiederanlaufs:
    /// hängt eine Zeile deutlich länger als ein SMTP-Roundtrip hier fest, ist der Lauf
    /// abgestürzt und die Erinnerung wird zurückgeholt statt still verloren zu gehen.</summary>
    public DateTimeOffset? ClaimedAt { get; set; }
}
