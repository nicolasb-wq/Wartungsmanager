using Wm.Domain.Maintenance.Application;

namespace Wm.Api.Reschedule;

/// <summary>Ansicht für die login-lose Verschiebe-Seite (ADR-0049) — nur eigene Daten.</summary>
public sealed record RescheduleViewDto(
    string CustomerName, string AssetLabel, string Status,
    DateOnly DueFrom, DateOnly DueUntil, DateTimeOffset? ScheduledStart,
    string OrgName, DateOnly? AlreadyRequestedDate,
    IReadOnlyList<DateOnly> Suggestions, DateOnly MinDate, DateOnly MaxDate,
    string? Impressum, string? Datenschutz);

public sealed record RescheduleSubmitDto(DateOnly Date);

/// <summary>
/// ADR-0049 — öffentliche, LOGIN-LOSE Verschiebe-Endpunkte. Wie der ICS-Feed AUSSERHALB
/// der Auth-Middleware; die gesamte Sicherheit trägt der signierte Token
/// (CustomerRescheduleService). Fehlerfälle antworten einheitlich 404 (kein
/// Enumerations-Signal). Pro-IP rate-limited (Program.cs, IsReschedulePath).
/// </summary>
public static class RescheduleEndpoints
{
    public static void MapRescheduleEndpoints(this IEndpointRouteBuilder app)
    {
        // Termin ansehen (Kunde öffnet den Mail-Link).
        app.MapGet("/reschedule/{token}", async (
            string token, CustomerRescheduleService svc, CancellationToken ct) =>
        {
            var r = await svc.GetAsync(token, ct);
            if (r is not CustomerRescheduleService.ViewResult.Ok ok) return Results.NotFound();
            var v = ok.View;
            return Results.Ok(new RescheduleViewDto(
                v.CustomerName, v.AssetLabel, v.Status.ToString(), v.DueFrom, v.DueUntil,
                v.ScheduledStart, v.OrgName, v.AlreadyRequestedDate,
                ok.Suggestions, ok.MinDate, ok.MaxDate, v.Impressum, v.Datenschutz));
        });

        // Wunschtermin eintragen (Kunde wählt ein Datum). Antworten:
        //  200 { requestedDate }  ·  404 (Token weg)  ·  422 { detail } (Datum/Status unpassend)
        app.MapPost("/reschedule/{token}", async (
            string token, RescheduleSubmitDto body, CustomerRescheduleService svc, CancellationToken ct) =>
        {
            var r = await svc.SubmitAsync(token, body.Date, ct);
            return r switch
            {
                CustomerRescheduleService.SubmitResult.Ok ok => Results.Ok(new { requestedDate = ok.RequestedDate }),
                CustomerRescheduleService.SubmitResult.Invalid inv =>
                    Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                        title: "Nicht möglich", detail: inv.Reason),
                _ => Results.NotFound(),
            };
        });
    }
}
