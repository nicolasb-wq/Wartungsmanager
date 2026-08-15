using Wm.Api.Common;
using Wm.Domain.Messaging.Application;
using Wm.Infrastructure.Audit;

namespace Wm.Api.Jobs;

/// <summary>{geplant, gesendet, umgeleitet, blockiert, fehlgeschlagen, verschoben} eines Erinnerungslaufs.</summary>
public sealed record ReminderRunDto(int Planned, int Sent, int Redirected, int Blocked, int Failed, int Deferred);

/// <summary>Vorschau des Wochen-Digests (ADR-0043): Kennzahlen + Betreff + Text, NICHTS
/// gesendet. skippedReason gesetzt, wenn keine Digest-Adresse hinterlegt ist.</summary>
public sealed record DigestPreviewDto(
    int Overdue, int DueThisMonth, int UnconfirmedNext7Days, int RetentionDue,
    string? Subject, string? Body, string? SkippedReason);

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
                + $"{report.Redirected} umgeleitet (Testmodus), {report.Blocked} blockiert, "
                + $"{report.Failed} fehlgeschlagen, {report.Deferred} verschoben (Tageslimit).", ct);

            // Z-05: `failed` gehört in die Antwort. Der Sendedienst isoliert jetzt pro Erinnerung —
            // ohne diese Zahl läse sich ein Lauf, in dem NICHTS rausging, wie ein Erfolg.
            // `deferred` (Tageslimit) ist bewusst getrennt von `blocked` (terminal): verschobene
            // Erinnerungen gehen in Folgeläufen raus, blockierte nie.
            return Results.Ok(new ReminderRunDto(
                planned, report.Sent, report.Redirected, report.Blocked, report.Failed, report.Deferred));
        });

        // Wochen-Digest-Vorschau (ADR-0043): rendert den Digest DIESER Org, ohne zu
        // senden — der Betrieb prüft Inhalt (inkl. Retention-Zeile) auf Knopfdruck statt
        // erst montags. Read-only, org-gebunden (RLS); daher nicht auditiert.
        api.MapPost("/weekly-digest/preview", async (
            WeeklyDigestService digest, CancellationToken ct) =>
        {
            var r = await digest.PreviewAsync(ct);
            return Results.Ok(new DigestPreviewDto(
                r.Digest.Overdue, r.Digest.DueThisMonth, r.Digest.UnconfirmedNext7Days,
                r.Digest.RetentionDue, r.Subject, r.Body, r.SkippedReason));
        });
    }
}
