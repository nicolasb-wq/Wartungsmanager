using Wm.Domain.Common;

namespace Wm.Domain.Maintenance;

public class MaintenancePlan : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid AssetId { get; set; }
    public int IntervalMonths { get; set; } = 12;
    public int? PreferredMonth { get; set; }
    public bool IsActive { get; set; } = true;
    public DateOnly? LastCompletedOn { get; set; }
    /// <summary>Optionale Vorlagen-Überschreibung (Migration 006); sonst Katalog-Default.</summary>
    public Guid? ChecklistTemplateId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Brücke zur puren Generierungslogik (AP 4.2).</summary>
    public PlanSnapshot ToSnapshot() => new(
        Id, IntervalMonths, PreferredMonth, IsActive, LastCompletedOn,
        // v2-Fund V2-3: NICHT DateOnly.FromDateTime(CreatedAt.UtcDateTime) — das ist genau das
        // UTC-vs-Berlin-Anti-Muster, gegen das WmZone (P-01) eingeführt wurde. CreatedOn speist
        // den Fallback-Ankermonat (TaskGeneration); ein Plan, der kurz nach Berliner Mitternacht
        // am Monatsersten angelegt wird, verankerte sonst dauerhaft einen Monat zu früh.
        WmZone.LocalDate(CreatedAt));
}

public class MaintenanceTask : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid PlanId { get; set; }
    public TaskStatus Status { get; set; } = TaskStatus.Due;
    public DateOnly DueFrom { get; set; }
    public DateOnly DueUntil { get; set; }
    public Guid? AssignedUserId { get; set; }
    public DateTimeOffset? ScheduledStart { get; set; }
    public DateTimeOffset? ScheduledEnd { get; set; }
    /// <summary>ADR-0049: vom Kunden online gewünschtes Verschiebe-Datum (Büro bestätigt).</summary>
    public DateOnly? CustomerRequestedDate { get; set; }
    public DateTimeOffset? CustomerRequestedAt { get; set; }
    /// <summary>Z-5: Verschiebe-Links, die VOR diesem Zeitpunkt ausgestellt wurden, sind
    /// ungültig. null = nie widerrufen (Migration 052).</summary>
    public DateTimeOffset? RescheduleRevokedBefore { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
