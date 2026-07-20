using Wm.Api.Common;
using Wm.Domain.Messaging.Application;
using Wm.Infrastructure.Audit;

namespace Wm.Api.Jobs;

/// <summary>{geplant, gesendet, umgeleitet, blockiert} eines Erinnerungslaufs.</summary>
public sealed record ReminderRunDto(int Planned, int Sent, int Redirected, int Blocked);

/// <summary>
/// Block-3 — Erinnerungen auf Knopfdruck (admin-only). Der nächtliche Hangfire-Job
/// (send-reminders, 03:00) läuft org-übergreifend; dieser Endpunkt fährt Plan→Send
/// NUR für die eigene Organisation (RLS-gebunden über den Request-Scope) — kein
/// Cross-Org-Effekt. Nützt dem Betrieb („jetzt senden") und macht die Zustellung
/// lokal gegen Mailpit sicht- und prüfbar. Der Testmodus-Schutz (Umleitung an die
/// Betriebsadresse) greift wie im Job über das SendGate. Siehe ADR-0015.
/// </summary>
public static class JobEndpoints
{
    public static void MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/jobs").RequireAuthorization("admin");

        api.MapPost("/run-reminders", async (
            ReminderPlanningService planning, ReminderSendService sending,
            AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var planned = await planning.PlanAsync(ct);
            var report = await sending.SendAsync(ct);

            var orgId = http.User.FindFirst("org")?.Value ?? "";
            await audit.AppendAsync(http.ActorUserId(), "reminders.run_manually", "organization", orgId,
                $"Erinnerungslauf manuell ausgelöst: {planned} geplant, {report.Sent} gesendet, "
                + $"{report.Redirected} umgeleitet (Testmodus), {report.Blocked} blockiert.", ct);

            return Results.Ok(new ReminderRunDto(
                planned, report.Sent, report.Redirected, report.Blocked));
        });
    }
}
