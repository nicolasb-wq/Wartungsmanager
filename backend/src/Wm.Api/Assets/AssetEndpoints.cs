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
            var (result, created) = await repo.CreateAssetAsync(propertyId, input.ToEntity(propertyId), ct);
            if (VerweisFehler(result) is { } refProblem) return refProblem;
            return created is null
                ? NotFound("Objekt nicht gefunden.")
                : Results.Created($"/api/v1/assets/{created.Id}", AssetDto.From(created));
        });   // Feldarbeit: Techniker erfasst neu vorgefundene Anlagen vor Ort (ADR-0014)

        api.MapPut("/assets/{id:guid}", async (
            Guid id, AssetInput input, AssetsRepository repo, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            var (result, updated) = await repo.UpdateAssetAsync(id, input.ToEntity(Guid.Empty), ct);
            if (VerweisFehler(result) is { } refProblem) return refProblem;
            return updated is null ? NotFound("Anlage nicht gefunden.") : Results.Ok(AssetDto.From(updated));
        });   // Feldarbeit: Techniker korrigiert Anlagen-Stammdaten (z. B. Seriennummer) vor Ort (ADR-0014)

        // PATCH = offline-/mergefähiger Schreibweg (ADR-0023): NUR geänderte Felder,
        // feldweiser Merge mit LWW-Konfliktauflösung. Antwort meldet aufgelöste Konflikte.
        api.MapPatch("/assets/{id:guid}", async (
            Guid id, AssetMergePatch patch, AssetsRepository repo, CancellationToken ct) =>
        {
            if (patch.Validate() is { } problem) return problem;
            var (result, outcome) = await repo.UpdateAssetMergeAsync(
                id, patch.ChangedFields, patch.Base.ToCarrier(), patch.Patch.ToCarrier(), patch.EditedAt, ct);
            if (VerweisFehler(result) is { } refProblem) return refProblem;
            return outcome is null
                ? NotFound("Anlage nicht gefunden.")
                : Results.Ok(new AssetMergeResult(AssetDto.From(outcome.Asset), outcome.Conflicts.ToArray()));
        });   // Feldarbeit/offline: Stammdaten ändern mit feldweisem Merge (ADR-0023)

        // Tombstone-Löschung (ADR-0023): baseUpdatedAt = Stand, den der Client sah.
        // Serverseitig zwischenzeitlich geändert ⇒ 409 Löschkonflikt.
        api.MapDelete("/assets/{id:guid}", async (
            Guid id, DateTimeOffset? baseUpdatedAt, AssetsRepository repo,
            Wm.Infrastructure.Audit.AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var r = await repo.DeleteAssetAsync(id, baseUpdatedAt, ct);
            // Prüfbefund P-16: Das Löschen einer Anlage entfernt zugleich HART ihre Zuordnung zu
            // Wartungsverträgen (Review-Fix F12) — also die Abrechnungsgrundlage. Diese Möglichkeit
            // bleibt bewusst bei ALLEN Rollen: Techniker bauen Anlagen im Feld aus und tun das auch
            // offline (eigene Outbox); ein Büro-Gate würde diesen Arbeitsablauf zerreißen.
            // Was fehlte, war die Nachvollziehbarkeit — ohne Eintrag verschwand die Abdeckung
            // spurlos. Ab jetzt steht im Protokoll, wer wann welche Anlage entfernt hat.
            if (r == AssetDeleteOutcome.Deleted)
                await audit.AppendAsync(http.ActorUserId(), "asset.deleted", "asset", id.ToString(),
                    "Anlage gelöscht; etwaige Wartungsvertrags-Zuordnungen wurden mit entfernt.", ct);
            return r switch
            {
                AssetDeleteOutcome.Deleted => Results.NoContent(),
                AssetDeleteOutcome.Conflict => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict, title: "Löschkonflikt",
                    detail: "Die Anlage wurde zwischenzeitlich geändert. Bitte erneut prüfen."),
                _ => NotFound("Anlage nicht gefunden."),
            };
        });   // Feldarbeit/offline: Anlage löschen (Soft-Delete) mit Löschkonflikt-Schutz (ADR-0023)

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

    /// <summary>
    /// Zweitprüfung Etappe 1 (Z-01) — mitgeschickte Verweise, die es für diesen Betrieb nicht gibt,
    /// als Feldfehler (422) melden. Vorher wurde eine FREMDE room_id/category_id anstandslos
    /// geschrieben (mandantenübergreifende Referenz, weil die FK-Prüfung RLS umgeht) und eine
    /// ERFUNDENE als 500 ausgeworfen. Beides ist hier zu Ende.
    /// </summary>
    private static IResult? VerweisFehler(AssetWriteResult result) => result switch
    {
        AssetWriteResult.UnknownRoom =>
            Validator.Single("roomId", "Dieser Raum gehört nicht zu diesem Objekt."),
        AssetWriteResult.UnknownCategory =>
            Validator.Single("categoryId", "Diese Anlagenart gibt es nicht."),
        _ => null,
    };
}
