using Wm.Api.Common;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Users;

public sealed record OrgDeletionStateDto(
    string OrgName, DateTimeOffset? RequestedAt, DateOnly? EffectiveOn, bool Pending, int GraceDays);

public sealed record OrgDeletionRequestDto(string ConfirmName);

/// <summary>
/// Z-25 — Konto- und Betriebslöschung durch den Betreiber (admin-only).
///
/// Pflicht für beide App-Stores: Apple Guideline 5.1.1(v) und Google User Data policy
/// verlangen die Löschung IN DER APP, wenn die App Kontoerstellung anbietet. Google
/// verlangt zusätzlich einen Weg über eine WEBSEITE, ohne die App installieren zu müssen —
/// den erfüllt dieselbe Route, weil diese Anwendung im Browser läuft: der Link fürs
/// Data-Safety-Formular ist „https://DEINE-DOMAIN/einstellungen" (Abschnitt „Betrieb und
/// Konto löschen"). Es braucht also keinen zweiten, separaten Weg.
///
/// Die Löschung ist unumkehrbar, sobald sie ausgeführt ist. Deshalb: Admin-Rolle,
/// zeichengenau eingetippter Betriebsname, 30 Tage Widerrufsfrist — und alles auditiert.
/// </summary>
public static class OrgDeletionEndpoints
{
    public static void MapOrgDeletionEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/org/deletion").RequireAuthorization("admin");

        api.MapGet("/", async (OrgDeletionService svc, CancellationToken ct) =>
        {
            var s = await svc.GetAsync(ct);
            return s is null
                ? Results.NotFound()
                : Results.Ok(new OrgDeletionStateDto(
                    s.OrgName, s.RequestedAt, s.EffectiveOn, s.Pending, OrgDeletionService.GraceDays));
        });

        api.MapPost("/", async (
            OrgDeletionRequestDto req, OrgDeletionService svc, AuditLogger audit, IClock clock,
            HttpContext http, CancellationToken ct) =>
        {
            var (result, effective) = await svc.RequestAsync(
                req.ConfirmName, http.ActorUserId(), clock.Now, ct);
            switch (result)
            {
                case OrgDeletionService.RequestResult.NotFound:
                    return Results.NotFound();
                case OrgDeletionService.RequestResult.NameMismatch:
                    // Bewusst OHNE den erwarteten Namen in der Antwort — die Bestätigung soll
                    // eine echte Hürde sein, kein Formular, das die Lösung mitliefert.
                    return Validator.Single("confirmName",
                        "Der eingegebene Name stimmt nicht mit dem Betriebsnamen überein.");
                case OrgDeletionService.RequestResult.AlreadyRequested:
                    return Validator.Single("confirmName",
                        $"Es läuft bereits ein Löschantrag (wirksam am {effective:dd.MM.yyyy}).");
            }

            await audit.AppendAsync(http.ActorUserId(), "org.deletion_requested", "organization",
                "self", $"Löschung beantragt, wirksam am {effective:dd.MM.yyyy}", ct);
            return Results.Ok(new { effectiveOn = effective, graceDays = OrgDeletionService.GraceDays });
        });

        api.MapDelete("/", async (
            OrgDeletionService svc, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (!await svc.CancelAsync(ct)) return Results.NotFound();
            await audit.AppendAsync(http.ActorUserId(), "org.deletion_cancelled", "organization",
                "self", "Löschantrag widerrufen", ct);
            return Results.NoContent();
        });
    }
}
