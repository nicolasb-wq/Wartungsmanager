using Wm.Api.Common;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Defects;

/// <summary>Vertrag §7 DefectDto (= Frontend DefectRow).</summary>
public sealed record DefectDto(
    Guid Id, Guid ProtocolId, string AssetLabel, string CustomerName,
    string Description, DefectSeverity Severity, bool RepairRecommended, DefectStatus Status,
    bool HasPhoto)
{
    public static DefectDto From(DefectRow r) => new(
        r.Id, r.ProtocolId, r.AssetLabel, r.CustomerName,
        r.Description, r.Severity, r.RepairRecommended, r.Status, r.HasPhoto);
}

public sealed record DefectStatusChangeRequest(DefectStatus Target);

/// <summary>B6 §7 — Verkaufschancen. Sortierung ist die Wahrheit im DefectService;
/// die Anzeigefelder (Anlage/Kunde) ergänzt das Query-Repo.</summary>
public static class DefectEndpoints
{
    public static void MapDefectEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/defects").RequireAuthorization();

        api.MapGet("/", async (DefectService service, DefectQueryRepository repo, CancellationToken ct) =>
        {
            var pipeline = await service.GetOpenPipelineAsync(ct);
            var labels = await repo.LabelsForAsync(pipeline.Items.Select(o => o.DefectId).ToList(), ct);
            // Reihenfolge des Service (priorisiert) beibehalten; Labels ergänzen.
            var dtos = pipeline.Items.Select(o =>
            {
                var (assetLabel, customerName, hasPhoto) =
                    labels.TryGetValue(o.DefectId, out var l) ? l : ("", "", false);
                return new DefectDto(o.DefectId, o.ProtocolId, assetLabel, customerName,
                    o.Description, o.Severity, o.RepairRecommended, o.Status, hasPhoto);
            }).ToList();
            return Results.Ok(dtos);
        });

        api.MapPost("/{id:guid}/status", async (
            Guid id, DefectStatusChangeRequest req, DefectService service,
            DefectQueryRepository repo, Wm.Infrastructure.Audit.AuditLogger audit, HttpContext http,
            CancellationToken ct) =>
        {
            await service.ChangeStatusAsync(id, req.Target, ct);   // 404/409 via Handler
            var row = await repo.GetRowAsync(id, ct);
            if (row is null)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound,
                    title: "Nicht gefunden", detail: "Mangel nicht gefunden.");

            await audit.AppendAsync(http.ActorUserId(), "defect.status_changed", "defect", id.ToString(),
                // Ohne Mangel-Freitext (ADR-0030): die Beschreibung kann PII enthalten
                // ("… bei Familie X"); das Audit referenziert den Mangel über die entity_id.
                $"Verkaufschance auf Status {Common.EnumWire.ToWire(row.Status)} gesetzt.", ct);
            return Results.Ok(DefectDto.From(row));
        }).RequireAuthorization("office");   // Verkaufschancen-Triage ist Büro/Dispo (ADR-0014)
    }
}
