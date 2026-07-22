using Wm.Infrastructure.Repositories;

namespace Wm.Api.Technicians;

/// <summary>Eine Nachricht im Büro↔Techniker-Verlauf (ADR-0052 ④b).</summary>
public sealed record TechnicianMessageDto(
    Guid Id, Guid TechnicianId, bool FromTechnician, string SenderName,
    string Body, Guid? RelatedTaskId, string? RelatedTaskLabel,
    DateTimeOffset CreatedAt, bool Read)
{
    public static TechnicianMessageDto From(TechnicianMessageView v) => new(
        v.Id, v.TechnicianId, v.FromTechnician, v.SenderName, v.Body,
        v.RelatedTaskId, v.RelatedTaskLabel, v.CreatedAt, v.Read);
}

public sealed record SendMessageRequest(string Body, Guid? RelatedTaskId);

/// <summary>
/// ADR-0052 (④b) — Büro↔Techniker-Nachrichten (beide Richtungen), optional an einen Termin.
///  * Büro (office): /technicians/{id}/messages (GET quittiert Techniker-Nachrichten als gelesen).
///  * Techniker (self): /me/messages — eigener Verlauf; /me/messages/unread-count fürs Badge.
/// Alles im Tenant-Scope (RLS); ein Termin-Bezug muss in der eigenen Org sichtbar sein.
/// </summary>
public static class TechnicianMessageEndpoints
{
    public static void MapTechnicianMessageEndpoints(this IEndpointRouteBuilder app)
    {
        // ---- Büro-Sicht (office-only): Verlauf EINES Technikers ----
        app.MapGet("/api/v1/technicians/{id:guid}/messages", async (
            Guid id, TechnicianMessageRepository repo, HttpContext http, CancellationToken ct) =>
        {
            await repo.MarkReadAsync(id, CurrentUser(http), ct);   // Büro liest die Techniker-Nachrichten
            var thread = await repo.GetThreadAsync(id, ct);
            return Results.Ok(thread.Select(TechnicianMessageDto.From).ToList());
        }).RequireAuthorization("office");

        app.MapPost("/api/v1/technicians/{id:guid}/messages", async (
            Guid id, SendMessageRequest body, TechnicianMessageRepository repo,
            TaskQueryRepository tasks, HttpContext http, CancellationToken ct) =>
        {
            if (!await tasks.TechnicianExistsAsync(id, ct))
                return Results.NotFound();
            if (await Reject(body, repo, ct) is { } problem)
                return problem;
            var msg = await repo.SendAsync(id, CurrentUser(http), body.Body.Trim(), body.RelatedTaskId, ct);
            return Results.Ok(TechnicianMessageDto.From(msg));
        }).RequireAuthorization("office");

        // ---- Techniker-Sicht (self): eigener Verlauf ----
        app.MapGet("/api/v1/me/messages", async (
            TechnicianMessageRepository repo, HttpContext http, CancellationToken ct) =>
        {
            var me = CurrentUser(http);
            await repo.MarkReadAsync(me, me, ct);   // markiert die Büro-Nachrichten an mich als gelesen
            var thread = await repo.GetThreadAsync(me, ct);
            return Results.Ok(thread.Select(TechnicianMessageDto.From).ToList());
        }).RequireAuthorization();

        app.MapGet("/api/v1/me/messages/unread-count", async (
            TechnicianMessageRepository repo, HttpContext http, CancellationToken ct) =>
        {
            var me = CurrentUser(http);
            return Results.Ok(new { count = await repo.UnreadForViewerAsync(me, me, ct) });
        }).RequireAuthorization();

        app.MapPost("/api/v1/me/messages", async (
            SendMessageRequest body, TechnicianMessageRepository repo, HttpContext http, CancellationToken ct) =>
        {
            var me = CurrentUser(http);
            if (await Reject(body, repo, ct) is { } problem)
                return problem;
            var msg = await repo.SendAsync(me, me, body.Body.Trim(), body.RelatedTaskId, ct);
            return Results.Ok(TechnicianMessageDto.From(msg));
        }).RequireAuthorization();
    }

    private static Guid CurrentUser(HttpContext http)
        => Guid.Parse(http.User.FindFirst("sub")!.Value);

    /// <summary>Gemeinsame Eingabeprüfung: leerer Text ⇒ 422; Termin-Bezug muss in der
    /// eigenen Org sichtbar sein (sonst Fremd-Leak/FK-Fehler) ⇒ 422. Sonst null.</summary>
    private static async Task<IResult?> Reject(
        SendMessageRequest body, TechnicianMessageRepository repo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Body))
            return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Leer", detail: "Die Nachricht darf nicht leer sein.");
        if (body.RelatedTaskId is { } tid && !await repo.TaskVisibleAsync(tid, ct))
            return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Unbekannter Termin", detail: "Der verknüpfte Termin ist nicht (mehr) verfügbar.");
        return null;
    }
}
