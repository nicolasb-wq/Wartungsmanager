using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Assets;

/// <summary>
/// B6 — Wartungspläne (Vertrag §4). PUT ruft nach dem Upsert
/// RecalculateAfterPlanChangeAsync (löscht offene unterminierte Zukunft, erzeugt
/// neu) und gibt {plan, deleted, created} zurück. GET liefert 404 bei fehlendem
/// aktivem Plan (apiFetchOrNull ⇒ null; sauberer als 200-null-Body).
/// </summary>
public static class PlanEndpoints
{
    public static void MapPlanEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/assets/{assetId:guid}/plan").RequireAuthorization();

        api.MapGet("/", async (Guid assetId, PlanRepository repo, CancellationToken ct) =>
        {
            var plan = await repo.GetActiveByAssetAsync(assetId, ct);
            return plan is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound,
                    title: "Nicht gefunden", detail: "Kein aktiver Wartungsplan für diese Anlage.")
                : Results.Ok(MaintenancePlanDto.From(plan));
        });

        api.MapPut("/", async (
            Guid assetId, PlanInput input, PlanRepository repo,
            MaintenancePlanService planService, IClock clock, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            // v2-Fund V2-2: `lastCompletedOn` ist Basis der Folge-Fälligkeit. Ein Zukunftsdatum
            // schöbe die nächste Wartung ins Nirgendwo — für diese Anlage würde nie wieder eine
            // fällige Aufgabe erzeugt. Der Protokoll-Abschluss weist ein Zukunftsdatum ebenso ab.
            if (input.LastCompletedOn is { } lc && lc > clock.Today)
                return Wm.Api.Common.Validator.Single("lastCompletedOn",
                    "Das Datum der letzten Wartung darf nicht in der Zukunft liegen.");

            var plan = await repo.UpsertAsync(
                assetId, input.IntervalMonths, input.PreferredMonth, input.LastCompletedOn, ct);
            if (plan is null)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound,
                    title: "Nicht gefunden", detail: "Anlage nicht gefunden.");

            var (deleted, created) = await planService.RecalculateAfterPlanChangeAsync(plan.Id, ct);
            return Results.Ok(new PlanSaveResponse(MaintenancePlanDto.From(plan), deleted, created));
        }).RequireAuthorization("office");   // Planpflege ist Büro/Dispo (ADR-0014)

        api.MapDelete("/", async (
            Guid assetId, PlanRepository repo, IMaintenanceTaskRepository tasks, IClock clock,
            CancellationToken ct) =>
        {
            // Deaktivieren + Regel-6-Löschung (offene unterminierte Zukunftsaufgaben).
            // Idempotent: kein Plan ⇒ trotzdem 204.
            var planId = await repo.DeactivateByAssetAsync(assetId, ct);
            if (planId is { } id)
                await tasks.DeleteUnscheduledFutureTasksAsync(id, clock.Today, ct);
            return Results.NoContent();
        }).RequireAuthorization("office");

        api.MapPost("/generate", async (
            Guid assetId, PlanRepository repo, MaintenancePlanService planService, CancellationToken ct) =>
        {
            var planId = await repo.GetIdByAssetAsync(assetId, ct);
            if (planId is not { } id)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound,
                    title: "Nicht gefunden", detail: "Kein Wartungsplan für diese Anlage.");
            // AUSDRÜCKLICHER Anstoß durch das Büro: Hier — und nur hier — gibt eine abgesagte
            // Aufgabe ihren Monat wieder frei. Das ist der Heilungsweg für eine versehentliche
            // Absage (der Status „storniert" ist terminal). Der Nachtlauf respektiert Absagen.
            var created = await planService.GenerateForPlanAsync(
                id, Wm.Domain.Maintenance.CancelledMonths.Regenerate, ct);
            return Results.Ok(new { created });
        }).RequireAuthorization("office");
    }
}
