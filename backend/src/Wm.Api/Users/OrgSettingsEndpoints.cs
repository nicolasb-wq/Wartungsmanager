using Wm.Api.Common;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Users;

public sealed record OrgSettingsDto(
    bool ExternalMailTestMode, bool ExternalRemindersEnabled, int ReminderLeadDays);

/// <summary>
/// D4 — Versand-Einstellungen der eigenen Org (admin-only). Der Testmodus ist der
/// Sicherheitsschalter für den Pilotbetrieb: solange AN, gehen externe
/// Erinnerungen an die Betriebsadresse statt an echte Kunden. „Scharf schalten"
/// (Testmodus AUS) ist eine bewusste Admin-Entscheidung.
/// </summary>
public static class OrgSettingsEndpoints
{
    public static void MapOrgSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/org/settings").RequireAuthorization("admin");

        api.MapGet("/", async (OrgSettingsService svc, CancellationToken ct) =>
        {
            var s = await svc.GetAsync(ct);
            return s is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Organisation nicht gefunden.")
                : Results.Ok(new OrgSettingsDto(
                    s.ExternalMailTestMode, s.ExternalRemindersEnabled, s.ReminderLeadDays));
        });

        api.MapPut("/", async (OrgSettingsDto req, OrgSettingsService svc, CancellationToken ct) =>
        {
            if (req.ReminderLeadDays is < 1 or > 90)
                return Validator.Single("reminderLeadDays", "Der Vorlauf muss zwischen 1 und 90 Tagen liegen.");

            var s = await svc.UpdateAsync(
                req.ExternalMailTestMode, req.ExternalRemindersEnabled, req.ReminderLeadDays, ct);
            return s is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Organisation nicht gefunden.")
                : Results.Ok(new OrgSettingsDto(
                    s.ExternalMailTestMode, s.ExternalRemindersEnabled, s.ReminderLeadDays));
        });
    }
}
