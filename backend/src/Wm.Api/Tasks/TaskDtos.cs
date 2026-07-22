using Wm.Infrastructure.Repositories;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Api.Tasks;

/// <summary>Vertrag §5 TaskDto (= Frontend MaintenanceTask). Status serialisiert
/// per globalem SnakeCaseLower-Converter als 'in_progress' etc.</summary>
public sealed record TaskDto(
    Guid Id, string AssetLabel, string CustomerName, string PostalCode, string City,
    TaskStatus Status, DateOnly DueFrom, DateOnly DueUntil, Guid? TechnicianId,
    DateTimeOffset? ScheduledStart, DateTimeOffset? ScheduledEnd,
    DateOnly? CustomerRequestedDate)
{
    public static TaskDto From(TaskRow r) => new(
        r.Id, r.AssetLabel, r.CustomerName, r.PostalCode, r.City,
        r.Status, r.DueFrom, r.DueUntil, r.TechnicianId,
        r.ScheduledStart, r.ScheduledEnd, r.CustomerRequestedDate);
}

public sealed record TechnicianDto(Guid Id, string Name)
{
    public static TechnicianDto From(TechnicianRow r) => new(r.Id, r.Name);
}

/// <summary>POST /tasks/{id}/status — {target} als Drahtwert ('scheduled' …).</summary>
public sealed record StatusChangeRequest(TaskStatus Target);

// ---- §5 bulk-assign ----
public sealed record BulkAssignRequest(List<Guid>? TaskIds, Guid TechnicianId);
public sealed record BulkItemOutcomeDto(Guid TaskId, bool Success, string? Error);

// ---- §5 bulk-schedule ----
public sealed record BulkScheduleItem(Guid TaskId, Guid TechnicianId, DateTimeOffset Start, DateTimeOffset End);
public sealed record BulkScheduleRequest(List<BulkScheduleItem>? Items, bool? OverrideConflicts);
public sealed record ConflictDto(Guid ExistingTaskId, DateTimeOffset OverlapStart, DateTimeOffset OverlapEnd);
public sealed record BulkOutcomeDto(Guid TaskId, bool Success, string? Error, IReadOnlyList<ConflictDto> Conflicts);
public sealed record BulkReportDto(IReadOnlyList<BulkOutcomeDto> Items);

// ---- §5 Umterminieren per Klick (Einzelaufgabe) — nutzt denselben Scheduler wie
// bulk-schedule, nur mit genau EINER Position. Techniker ist wählbar (Wechsel
// möglich); ein Terminkonflikt blockiert hart (kein Override, wie der Batch). ----
public sealed record RescheduleRequest(Guid TechnicianId, DateTimeOffset Start, DateTimeOffset End);
