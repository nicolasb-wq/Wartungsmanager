using Wm.Api.Common;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Users;

public sealed record OrgSettingsDto(
    bool ExternalMailTestMode, bool ExternalRemindersEnabled, IReadOnlyList<int> ReminderLeadDaysList,
    int DefaultWeeklyCapacity,   // C2 (ADR-0057)
    int QuoteTaxRatePercent, bool SmallBusiness);   // D1 (ADR-0060)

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
        var api = app.MapGroup("/api/v1/org/settings").RequireAuthorization("admin");

        api.MapGet("/", async (OrgSettingsService svc, CancellationToken ct) =>
        {
            var s = await svc.GetAsync(ct);
            return s is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Organisation nicht gefunden.")
                : Results.Ok(new OrgSettingsDto(
                    s.ExternalMailTestMode, s.ExternalRemindersEnabled, s.ReminderLeadDaysList,
                    s.DefaultWeeklyCapacity, s.QuoteTaxRatePercent, s.SmallBusiness));
        });

        api.MapPut("/", async (
            OrgSettingsDto req, OrgSettingsService svc, AuditLogger audit, HttpContext http,
            CancellationToken ct) =>
        {
            // Staffel-Vorläufe normalisieren (ADR-0048): 1..5 Stufen, je 1..90 Tage.
            var leads = OrgSettingsService.NormalizeLeadDays(req.ReminderLeadDaysList);
            if (leads is null)
                return Validator.Single("reminderLeadDaysList",
                    "Bitte 1 bis 5 Vorlauf-Stufen angeben, jede zwischen 1 und 90 Tagen.");
            // C2 (ADR-0057): Soll-Kapazität 1..200.
            var capacity = OrgSettingsService.NormalizeCapacity(req.DefaultWeeklyCapacity);
            if (capacity is null)
                return Validator.Single("defaultWeeklyCapacity",
                    "Die Soll-Kapazität muss zwischen 1 und 200 Terminen pro Woche liegen.");
            // D1 (ADR-0060): MwSt-Satz 0..100.
            if (req.QuoteTaxRatePercent is < 0 or > 100)
                return Validator.Single("quoteTaxRatePercent", "Der MwSt-Satz muss zwischen 0 und 100 liegen.");

            var before = await svc.GetAsync(ct);
            var s = await svc.UpdateAsync(
                req.ExternalMailTestMode, req.ExternalRemindersEnabled, leads, capacity.Value,
                req.QuoteTaxRatePercent, req.SmallBusiness, ct);
            if (s is null)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Organisation nicht gefunden.");

            await audit.AppendAsync(http.ActorUserId(), "org.settings_changed", "organization",
                http.User.FindFirst("org")?.Value ?? "", SummariseSettings(before, s), ct);
            return Results.Ok(new OrgSettingsDto(
                s.ExternalMailTestMode, s.ExternalRemindersEnabled, s.ReminderLeadDaysList,
                s.DefaultWeeklyCapacity, s.QuoteTaxRatePercent, s.SmallBusiness));
        });
    }

    /// <summary>Menschenlesbarer Klartext fürs Protokoll; hebt das Scharfschalten hervor.</summary>
    private static string SummariseSettings(OrgSettings? before, OrgSettings after)
    {
        var parts = new List<string>();
        if (before is null || before.ExternalMailTestMode != after.ExternalMailTestMode)
            parts.Add(after.ExternalMailTestMode
                ? "Testmodus aktiviert"
                : "Testmodus DEAKTIVIERT (Erinnerungen gehen jetzt an echte Kunden)");
        if (before is null || before.ExternalRemindersEnabled != after.ExternalRemindersEnabled)
            parts.Add(after.ExternalRemindersEnabled ? "Erinnerungen aktiviert" : "Erinnerungen deaktiviert");
        if (before is null || !before.ReminderLeadDaysList.SequenceEqual(after.ReminderLeadDaysList))
            parts.Add($"Erinnerungs-Vorlauf auf {string.Join("/", after.ReminderLeadDaysList)} Tage gesetzt");
        if (before is null || before.DefaultWeeklyCapacity != after.DefaultWeeklyCapacity)
            parts.Add($"Soll-Kapazität auf {after.DefaultWeeklyCapacity} Termine/Woche gesetzt");
        if (before is null || before.QuoteTaxRatePercent != after.QuoteTaxRatePercent || before.SmallBusiness != after.SmallBusiness)
            parts.Add(after.SmallBusiness ? "Kleinunternehmer (keine MwSt)" : $"Angebots-MwSt auf {after.QuoteTaxRatePercent}%");
        return parts.Count == 0 ? "Versand-Einstellungen gespeichert (unverändert)." : string.Join("; ", parts) + ".";
    }
}
