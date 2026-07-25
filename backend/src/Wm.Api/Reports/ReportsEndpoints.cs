using Wm.Infrastructure.Repositories;

namespace Wm.Api.Reports;

/// <summary>
/// D4 (ADR-0065) — Auswertungen (office-only). Eine Jahres-Kennzahlensicht über die
/// vorhandenen Belege; kein eigenes Datenmodell. `year` optional (Standard: laufendes Jahr).
/// </summary>
public static class ReportsEndpoints
{
    public static void MapReportsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/reports/yearly", async (
            int? year, ReportsRepository repo, CancellationToken ct) =>
        {
            var y = year ?? DateTime.UtcNow.Year;
            // Plausible Grenzen, damit keine Unsinns-Jahre die Query fluten.
            if (y is < 2000 or > 2100)
                return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                    title: "Ungültiges Jahr", detail: "Bitte ein Jahr zwischen 2000 und 2100 wählen.");
            return Results.Ok(await repo.YearlyAsync(y, ct));
        }).RequireAuthorization("office");
    }
}
