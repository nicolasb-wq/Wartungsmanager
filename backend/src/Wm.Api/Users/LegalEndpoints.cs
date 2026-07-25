using Wm.Api.Common;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Users;

public sealed record LegalTextsDto(string? Impressum, string? Datenschutz, string? Agb);

/// <summary>
/// A3 (ADR-0068) — Rechtstexte des Betriebs (admin-only): Impressum, Datenschutzerklärung,
/// AGB. Frei bearbeitbare Langtexte, alle optional. Impressum + Datenschutz erscheinen
/// zusätzlich auf der login-losen Kunden-Portalseite (Terminverschiebung).
/// </summary>
public static class LegalEndpoints
{
    // Rechtstexte sind Langtexte (mehrere Absätze) — großzügig, aber gedeckelt, damit
    // niemand die Zeile aufbläht.
    private const int MaxLen = 20000;

    public static void MapLegalEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/org/legal").RequireAuthorization("admin");

        api.MapGet("/", async (LegalTextsService svc, CancellationToken ct) =>
        {
            var t = await svc.GetAsync(ct);
            return t is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Organisation nicht gefunden.")
                : Results.Ok(ToDto(t));
        });

        api.MapPut("/", async (
            LegalTextsDto req, LegalTextsService svc, AuditLogger audit, HttpContext http,
            CancellationToken ct) =>
        {
            var v = new Validator();
            foreach (var (field, value) in new[]
            {
                ("impressum", req.Impressum), ("datenschutz", req.Datenschutz), ("agb", req.Agb),
            })
                v.Check(value is null || value.Length <= MaxLen, field, $"Höchstens {MaxLen} Zeichen.");
            if (v.ToResult() is { } problem) return problem;

            var updated = await svc.UpdateAsync(new LegalTexts(req.Impressum, req.Datenschutz, req.Agb), ct);
            if (updated is null)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Organisation nicht gefunden.");

            await audit.AppendAsync(http.ActorUserId(), "org.legal_changed", "organization",
                http.User.FindFirst("org")?.Value ?? "", "Rechtstexte geändert.", ct);
            return Results.Ok(ToDto(updated));
        });
    }

    private static LegalTextsDto ToDto(LegalTexts t) => new(t.Impressum, t.Datenschutz, t.Agb);
}
