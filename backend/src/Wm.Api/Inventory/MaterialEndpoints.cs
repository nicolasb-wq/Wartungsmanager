using Wm.Api.Common;
using Wm.Domain.Inventory;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Inventory;

public sealed record MaterialInputDto(
    string Name, string? Unit, decimal MinStock, int PurchasePriceCents, int SalePriceCents, bool Active);
public sealed record MovementRequest(decimal Delta, string Reason, string? Note);

/// <summary>
/// D3 (ADR-0066) — Lager/Material (office-only). Artikel-Stammdaten + Bestandsbewegungen.
/// Der Bestand ändert sich NUR über Bewegungen (append-only Historie).
/// </summary>
public static class MaterialEndpoints
{
    public static void MapMaterialEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/materials").RequireAuthorization("office");

        api.MapGet("/", async (MaterialRepository repo, CancellationToken ct) =>
            Results.Ok(await repo.ListAsync(ct)));

        api.MapGet("/{id:guid}", async (Guid id, MaterialRepository repo, CancellationToken ct) =>
        {
            var m = await repo.GetAsync(id, ct);
            return m is null ? NotFound() : Results.Ok(m);
        });

        api.MapPost("/", async (
            MaterialInputDto req, MaterialRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (Validate(req) is { } problem) return problem;
            var id = await repo.CreateAsync(ToInput(req), ct);
            await audit.AppendAsync(http.ActorUserId(), "material.created", "material", id.ToString(),
                $"Artikel {req.Name.Trim()} angelegt.", ct);
            return Results.Created($"/api/v1/materials/{id}", await repo.GetAsync(id, ct));
        });

        api.MapPut("/{id:guid}", async (
            Guid id, MaterialInputDto req, MaterialRepository repo, CancellationToken ct) =>
        {
            if (Validate(req) is { } problem) return problem;
            var ok = await repo.UpdateAsync(id, ToInput(req), ct);
            return ok is null ? NotFound() : Results.Ok(await repo.GetAsync(id, ct));
        });

        api.MapPost("/{id:guid}/movements", async (
            Guid id, MovementRequest req, MaterialRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (req.Delta == 0)
                return Validator.Single("delta", "Die Menge darf nicht 0 sein.");
            if (!EnumWire.TryParse(req.Reason, out MovementReason reason))
                return Validator.Single("reason", "Ungültiger Grund (purchase, consumption, correction).");

            var result = await repo.AddMovementAsync(id, req.Delta, reason, req.Note, ct);
            switch (result)
            {
                case SetMovementResult.NotFound: return NotFound();
                case SetMovementResult.NegativeStock:
                    return Validator.Single("delta", "Der Bestand würde negativ — so viel ist nicht vorhanden.");
            }

            var m = await repo.GetAsync(id, ct);
            await audit.AppendAsync(http.ActorUserId(), "material.movement", "material", id.ToString(),
                $"Bestandsbewegung {req.Delta:+0.##;-0.##} {m!.Unit} ({req.Reason}) für {m.Name}.", ct);
            return Results.Ok(m);
        });
    }

    private static MaterialInput ToInput(MaterialInputDto r) =>
        new(r.Name, r.Unit ?? "Stk", r.MinStock, r.PurchasePriceCents, r.SalePriceCents, r.Active);

    private static IResult? Validate(MaterialInputDto r)
    {
        var v = new Validator();
        v.Check(!string.IsNullOrWhiteSpace(r.Name), "name", "Bitte einen Namen angeben.");
        v.Check(r.MinStock >= 0, "minStock", "Der Mindestbestand darf nicht negativ sein.");
        v.Check(r.PurchasePriceCents >= 0, "purchasePriceCents", "Der Einkaufspreis darf nicht negativ sein.");
        v.Check(r.SalePriceCents >= 0, "salePriceCents", "Der Verkaufspreis darf nicht negativ sein.");
        return v.ToResult();
    }

    private static IResult NotFound()
        => Results.Problem(statusCode: 404, title: "Nicht gefunden", detail: "Artikel nicht gefunden.");
}
