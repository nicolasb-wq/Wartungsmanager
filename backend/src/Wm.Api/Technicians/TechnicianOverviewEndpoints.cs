using Wm.Domain.Maintenance;
using Wm.Infrastructure.Repositories;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Api.Technicians;

/// <summary>Ein Termin (vergangen/kommend) in der Techniker-Übersicht.</summary>
public sealed record TechnicianAppointmentDto(
    Guid TaskId, DateTimeOffset Start, string CustomerName, string AssetLabel, string City, TaskStatus Status)
{
    public static TechnicianAppointmentDto From(TechnicianAppointment a) =>
        new(a.TaskId, a.Start, a.CustomerName, a.AssetLabel, a.City, a.Status);
}

/// <summary>Auslastung + Kontext eines Technikers (Büro-Sicht, ADR-0051 ④a).</summary>
public sealed record TechnicianOverviewDto(
    Guid Id, string Name, int UpcomingCount, int Next7Count, int OpenCount,
    IReadOnlyList<string> Customers,
    IReadOnlyList<TechnicianAppointmentDto> Upcoming,
    IReadOnlyList<TechnicianAppointmentDto> RecentPast,
    int UnreadCount, int CapacityPerWeek)
{
    public static TechnicianOverviewDto From(TechnicianOverview o) => new(
        o.Id, o.Name, o.UpcomingCount, o.Next7Count, o.OpenCount, o.Customers,
        o.Upcoming.Select(TechnicianAppointmentDto.From).ToList(),
        o.RecentPast.Select(TechnicianAppointmentDto.From).ToList(),
        o.UnreadCount, o.CapacityPerWeek);
}

/// <summary>
/// ADR-0051 (④a) — Büro-Seite „Techniker": GET /technicians/overview (office-only). Reiner
/// Lesezugriff im Tenant-Scope; Auslastung + zugeordnete Kunden + vergangene/kommende Termine.
/// </summary>
public static class TechnicianOverviewEndpoints
{
    public static void MapTechnicianOverviewEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/technicians/overview", async (
            TechnicianOverviewRepository repo, HttpContext http, CancellationToken ct) =>
        {
            // C1 (ADR-0056): „neu"-Zähler pro Büro-Nutzer ⇒ aktuellen Nutzer mitgeben.
            var viewer = Guid.Parse(http.User.FindFirst("sub")!.Value);
            var overview = await repo.GetAsync(viewer, ct);
            return Results.Ok(overview.Select(TechnicianOverviewDto.From).ToList());
        }).RequireAuthorization("office");
    }
}
