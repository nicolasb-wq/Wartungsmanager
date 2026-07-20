using Wm.Api.Common;
using Wm.Infrastructure.Audit;

namespace Wm.Api.Audit;

public sealed record AuditEntryDto(
    long Id, DateTimeOffset CreatedAt, Guid? UserId, string? ActorName,
    string Action, string Entity, string EntityId, string Summary);

/// <summary>
/// Aktivitätsprotokoll (Migration 018) — NUR Admins (Policy "admin"). Reines
/// Lesen; geschrieben wird ausschließlich append-only vom AuditLogger an den
/// jeweiligen Aktionen. Neueste zuerst, paged.
/// </summary>
public static class AuditEndpoints
{
    public static void MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/audit", async (
            int? page, int? pageSize, AuditLogger audit, CancellationToken ct) =>
        {
            var p = PageParams.From(page, pageSize);
            var result = await audit.ListAsync(p.Page, p.PageSize, ct);
            return Results.Ok(new Paged<AuditEntryDto>(
                result.Items.Select(a => new AuditEntryDto(
                    a.Id, a.CreatedAt, a.UserId, a.ActorName, a.Action, a.Entity, a.EntityId, a.Summary)).ToList(),
                p.Page, p.PageSize, result.Total));
        }).RequireAuthorization("admin");
    }
}
