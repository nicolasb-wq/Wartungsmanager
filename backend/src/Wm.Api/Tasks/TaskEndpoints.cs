using Wm.Infrastructure.Audit;
using Wm.Api.Common;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Repositories;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Api.Tasks;

/// <summary>B6 — Aufgaben & Terminierung (Vertrag §5).</summary>
public static class TaskEndpoints
{
    public static void MapTaskEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization();

        // GET /tasks?status=&month=&postalCode=&history=
        //
        // `history` = Rückschau auf die ABGESCHLOSSENE Historie in Monaten (Vorgabe 12);
        // `history=all` hebt das Fenster auf (Export/Prüfung), `history=0` heisst keine
        // Rückschau (Grenze = heute). OFFENE Aufgaben liefert die Liste IMMER
        // vollständig — auch jahrealt Überfälliges. Vorher gab es kein Fenster: die
        // Antwort trug jede jemals erzeugte Aufgabe der Organisation und wuchs mit jedem
        // Betriebsjahr, obwohl keine Ansicht die Altdaten zeigt — und das Telefon des
        // Technikers spiegelt die ganze Antwort in den Offline-Speicher.
        api.MapGet("/tasks", async (
            string? status, string? month, string? postalCode, string? history,
            TaskQueryRepository repo, HttpContext http,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            var statusFilter = EnumWire.TryParse<TaskStatus>(status, out var s) ? s : (TaskStatus?)null;
            int? year = null, m = null;
            if (!string.IsNullOrEmpty(month))
            {
                var parts = month.Split('-');
                if (parts.Length == 2 && int.TryParse(parts[0], out var y) && int.TryParse(parts[1], out var mm))
                    (year, m) = (y, mm);
            }

            int? historyMonths = TaskQueryRepository.DefaultHistoryMonths;
            if (!string.IsNullOrWhiteSpace(history))
            {
                var h = history.Trim();
                if (string.Equals(h, "all", StringComparison.OrdinalIgnoreCase))
                    historyMonths = null;
                else if (int.TryParse(h, out var hm) && hm >= 0)
                    historyMonths = hm;
                else
                    return Validator.Single("history",
                        "Die Rückschau muss eine Monatszahl (0 oder mehr) oder „all\" sein.");
            }

            var list = await repo.ListAsync(statusFilter, year, m, postalCode?.Trim(), historyMonths, ct);

            // Abschneiden darf NIE still passieren: der Aufrufer bekommt es am Kopf zu
            // sehen, und der Betreiber im Protokoll. Mit dem Historienfenster ist das ein
            // Netz, das im Normalbetrieb nicht greift.
            if (list.Truncated)
            {
                http.Response.Headers["X-Wm-Result-Truncated"] = "true";
                http.Response.Headers["X-Wm-Result-Limit"] =
                    TaskQueryRepository.MaxRows.ToString(System.Globalization.CultureInfo.InvariantCulture);
                logs.CreateLogger("Wm.Api.Tasks").LogWarning(
                    "Aufgabenliste bei {Limit} Zeilen abgeschnitten (history={History}) — "
                    + "die Abfrage braucht engere Filter oder der Betrieb ist über die Auslegung gewachsen.",
                    TaskQueryRepository.MaxRows, historyMonths?.ToString() ?? "all");
            }
            return Results.Ok(list.Rows.Select(TaskDto.From).ToList());
        });

        // GET /technicians
        api.MapGet("/technicians", async (TaskQueryRepository repo, CancellationToken ct) =>
            Results.Ok((await repo.TechniciansAsync(ct)).Select(TechnicianDto.From).ToList()));

        // POST /tasks/{id}/status  (Domänen-Exceptions → 404/409 via Handler)
        api.MapPost("/tasks/{id:guid}/status", async (
            Guid id, StatusChangeRequest req, TaskStatusService service,
            TaskQueryRepository repo, CancellationToken ct) =>
        {
            await service.ChangeStatusAsync(id, req.Target, ct);
            var row = await repo.GetByIdAsync(id, ct);
            return row is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound,
                    title: "Nicht gefunden", detail: "Aufgabe nicht gefunden.")
                : Results.Ok(TaskDto.From(row));
        });

        // POST /tasks/bulk-assign  (Dispo/Büro — ADR-0014)
        api.MapPost("/tasks/bulk-assign", async (
            BulkAssignRequest req, BulkAssignService service, TaskQueryRepository repo,
            CancellationToken ct) =>
        {
            if (req.TaskIds is not { Count: > 0 })
                return Validator.Single("taskIds", "Es wurde keine Aufgabe ausgewählt.");
            if (!await repo.TechnicianExistsAsync(req.TechnicianId, ct))
                return Validator.Single("technicianId", "Techniker nicht gefunden.");

            var outcomes = await service.AssignAsync(req.TaskIds, req.TechnicianId, ct);
            return Results.Ok(outcomes.Select(o =>
                new BulkItemOutcomeDto(o.TaskId, o.Success, o.Error)).ToList());
        }).RequireAuthorization("office");

        // POST /tasks/bulk-schedule  (Dispo/Büro — ADR-0014)
        api.MapPost("/tasks/bulk-schedule", async (
            BulkScheduleRequest req, BulkSchedulingService service, TaskQueryRepository repo,
            CancellationToken ct) =>
        {
            var items = req.Items ?? [];
            // Sicherheit (ADR-0031): jeden Zieltechniker gegen die EIGENE Org prüfen
            // (TechnicianExistsAsync ist org-gescopet). Sonst könnte ein fremder/erratener
            // User-GUID gesetzt werden — assigned_user_id-FK zeigt auf die GLOBALE
            // app_user-Tabelle, und der Überlappungs-Constraint ist org-übergreifend
            // (Terminkonflikt-Orakel über fremde Kalender). Kein gültiger Techniker ⇒ 422.
            foreach (var techId in items.Select(i => i.TechnicianId).Distinct())
                if (!await repo.TechnicianExistsAsync(techId, ct))
                    return Validator.Single("technicianId", "Techniker nicht gefunden.");

            var requests = items
                .Select(i => new BulkScheduler.Request(i.TaskId, i.TechnicianId, i.Start, i.End))
                .ToList();
            var report = await service.ScheduleAsync(requests, req.OverrideConflicts ?? false, ct);
            return Results.Ok(new BulkReportDto(report.Items.Select(i => new BulkOutcomeDto(
                i.TaskId, i.Success, i.Error,
                i.Conflicts.Select(c => new ConflictDto(c.ExistingTaskId, c.OverlapStart, c.OverlapEnd)).ToList()
            )).ToList()));
        }).RequireAuthorization("office");

        // POST /tasks/{id}/reschedule  — Umterminieren per Klick (ADR-0026): eine
        // einzelne Aufgabe auf einen neuen Slot legen (Techniker wählbar). Nutzt
        // denselben BulkSchedulingService mit genau EINER Position; ein Konflikt
        // blockiert hart (kein Override — das DB-Netz aus Migration 017 verböte ihn
        // ohnehin). Ergebnis als Einzel-Outcome (Erfolg oder Konflikt + Kollisionen).
        api.MapPost("/tasks/{id:guid}/reschedule", async (
            Guid id, RescheduleRequest req, BulkSchedulingService service,
            TaskQueryRepository repo, CancellationToken ct) =>
        {
            // Sicherheit (ADR-0031): Zieltechniker muss zur EIGENEN Org gehören —
            // sonst Cross-Org-Zuweisung + Konflikt-Orakel (siehe bulk-schedule). 422.
            if (!await repo.TechnicianExistsAsync(req.TechnicianId, ct))
                return Validator.Single("technicianId", "Techniker nicht gefunden.");

            var request = new BulkScheduler.Request(id, req.TechnicianId, req.Start, req.End);
            var report = await service.ScheduleAsync([request], overrideConflicts: false, ct);
            var i = report.Items[0];
            var outcome = new BulkOutcomeDto(i.TaskId, i.Success, i.Error,
                i.Conflicts.Select(c => new ConflictDto(c.ExistingTaskId, c.OverlapStart, c.OverlapEnd)).ToList());
            return Results.Ok(outcome);
        }).RequireAuthorization("office");

        // POST /tasks/{id}/reschedule-link/revoke — Z-5: alle bereits verschickten
        // Verschiebe-Links dieser Aufgabe abschalten. Braucht man, wenn die Erinnerung an
        // die falsche Adresse ging oder ein Kunde meldet, dass jemand Fremdes den Link hat.
        // Vorher gab es dafür KEINEN Weg: ein einmal verschickter Link galt ewig.
        // Auditiert, weil es eine sicherheitsrelevante Handlung ist.
        api.MapPost("/tasks/{id:guid}/reschedule-link/revoke", async (
            Guid id, TaskQueryRepository repo, AuditLogger audit, IClock clock,
            HttpContext http, CancellationToken ct) =>
        {
            if (!await repo.RevokeRescheduleLinksAsync(id, clock.Now, ct)) return Results.NotFound();
            await audit.AppendAsync(http.ActorUserId(), "task.reschedule_link_revoked", "task",
                id.ToString(), "Verschiebe-Links dieser Aufgabe widerrufen", ct);
            return Results.NoContent();
        }).RequireAuthorization("office");
    }
}
