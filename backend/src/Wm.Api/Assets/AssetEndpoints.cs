using Wm.Api.Common;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Assets;

/// <summary>B6 — Objekte, Räume, Anlagen, Katalog (Vertrag §3).</summary>
public static class AssetEndpoints
{
    public static void MapAssetEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization();

        // ---- Objekte ----
        api.MapGet("/customers/{customerId:guid}/properties", async (
            Guid customerId, AssetsRepository repo, CancellationToken ct) =>
            Results.Ok((await repo.PropertiesByCustomerAsync(customerId, ct))
                .Select(PropertyDto.From).ToList()));

        api.MapPost("/customers/{customerId:guid}/properties", async (
            Guid customerId, PropertyInput input, AssetsRepository repo, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            var created = await repo.CreatePropertyAsync(customerId, input.ToEntity(customerId), ct);
            return created is null
                ? NotFound("Kunde nicht gefunden.")
                : Results.Created($"/api/v1/properties/{created.Id}", PropertyDto.From(created));
        }).RequireAuthorization("office");

        api.MapPut("/properties/{id:guid}", async (
            Guid id, PropertyInput input, AssetsRepository repo, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            var updated = await repo.UpdatePropertyAsync(id, input.ToEntity(Guid.Empty), ct);
            return updated is null ? NotFound("Objekt nicht gefunden.") : Results.Ok(PropertyDto.From(updated));
        }).RequireAuthorization("office");

        // ---- Räume ----
        api.MapGet("/properties/{propertyId:guid}/rooms", async (
            Guid propertyId, AssetsRepository repo, CancellationToken ct) =>
            Results.Ok((await repo.RoomsByPropertyAsync(propertyId, ct)).Select(RoomDto.From).ToList()));

        api.MapPost("/properties/{propertyId:guid}/rooms", async (
            Guid propertyId, RoomInput input, AssetsRepository repo, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            var created = await repo.CreateRoomAsync(propertyId, input.Name!, ct);
            return created is null
                ? NotFound("Objekt nicht gefunden.")
                : Results.Created($"/api/v1/rooms/{created.Id}", RoomDto.From(created));
        });   // Feldarbeit: Techniker legt Räume zum Platzieren von Anlagen an (ADR-0014)

        // ---- Anlagen ----
        api.MapGet("/properties/{propertyId:guid}/assets", async (
            Guid propertyId, AssetsRepository repo, CancellationToken ct) =>
            Results.Ok((await repo.AssetsByPropertyAsync(propertyId, ct)).Select(AssetDto.From).ToList()));

        api.MapPost("/properties/{propertyId:guid}/assets", async (
            Guid propertyId, AssetInput input, AssetsRepository repo, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            var created = await repo.CreateAssetAsync(propertyId, input.ToEntity(propertyId), ct);
            return created is null
                ? NotFound("Objekt nicht gefunden.")
                : Results.Created($"/api/v1/assets/{created.Id}", AssetDto.From(created));
        });   // Feldarbeit: Techniker erfasst neu vorgefundene Anlagen vor Ort (ADR-0014)

        api.MapPut("/assets/{id:guid}", async (
            Guid id, AssetInput input, AssetsRepository repo, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            var updated = await repo.UpdateAssetAsync(id, input.ToEntity(Guid.Empty), ct);
            return updated is null ? NotFound("Anlage nicht gefunden.") : Results.Ok(AssetDto.From(updated));
        });   // Feldarbeit: Techniker korrigiert Anlagen-Stammdaten (z. B. Seriennummer) vor Ort (ADR-0014)

        // ---- Katalog (Umlaut-/case-insensitive Suche ≡ Mock) ----
        api.MapGet("/asset-categories", async (
            string? search, AssetsRepository repo, CancellationToken ct) =>
        {
            var all = await repo.AllCategoriesAsync(ct);
            var q = search?.Trim();
            var filtered = string.IsNullOrEmpty(q)
                ? all
                : all.Where(c => SearchNormalization.Normalize(c.Name)
                    .Contains(SearchNormalization.Normalize(q), StringComparison.Ordinal));
            return Results.Ok(filtered.Select(AssetCategoryDto.From).ToList());
        });
    }

    private static IResult NotFound(string detail)
        => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden", detail: detail);
}
