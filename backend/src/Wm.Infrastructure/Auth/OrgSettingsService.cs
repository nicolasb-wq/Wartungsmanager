using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Auth;

/// <summary>Versand-Einstellungen der eigenen Org (D4/AP 6.2). external_mail_test_mode
/// ist der Sicherheits-Schalter für den Pilotbetrieb: solange AN, gehen externe
/// Erinnerungen an die Betriebsadresse statt an Kunden.</summary>
public sealed record OrgSettings(
    bool ExternalMailTestMode, bool ExternalRemindersEnabled, IReadOnlyList<int> ReminderLeadDaysList,
    int DefaultWeeklyCapacity,   // C2 (ADR-0057): org-weite Soll-Kapazität (Termine/Woche)
    int QuoteTaxRatePercent, bool SmallBusiness);   // D1 (ADR-0060): MwSt für neue Angebote

/// <summary>
/// Liest/aktualisiert die org-eigenen Versand-Einstellungen (RLS-scoped auf die
/// eigene Org). Der GLOBALE Kill-Switch (app_config) bleibt bewusst außen vor —
/// den legt nur der Betreiber per psql um (Migration 010), nie die App.
/// </summary>
public sealed class OrgSettingsService(WmDbContext ctx, ITenantContext tenant)
{
    public Task<OrgSettings?> GetAsync(CancellationToken ct = default)
        => ctx.InTxAsync(async () => await ctx.Organizations.AsNoTracking()
            .Where(o => o.Id == tenant.RequiredOrganizationId)
            .Select(o => new OrgSettings(
                o.ExternalMailTestMode, o.ExternalRemindersEnabled, o.ReminderLeadDaysList,
                o.DefaultWeeklyCapacity, o.QuoteTaxRatePercent, o.SmallBusiness))
            .Cast<OrgSettings?>()
            .SingleOrDefaultAsync(ct), ct);

    /// <summary>Begrenzt die Soll-Kapazität auf 1..200 (spiegelt den DB-CHECK, Migration 033).
    /// null/außerhalb ⇒ null ⇒ der Endpoint antwortet 422.</summary>
    public static int? NormalizeCapacity(int? raw)
        => raw is >= 1 and <= 200 ? raw : null;

    /// <summary>Normalisiert die Staffel-Liste (ADR-0048): eindeutig, absteigend, jeder Wert
    /// 1..90, 1..5 Stufen. Liefert null, wenn ungültig (Endpoint ⇒ 422).</summary>
    public static IReadOnlyList<int>? NormalizeLeadDays(IReadOnlyList<int>? raw)
    {
        var cleaned = (raw ?? []).Where(n => n is >= 1 and <= 90).Distinct()
            .OrderByDescending(n => n).ToArray();
        return cleaned.Length is >= 1 and <= 5 ? cleaned : null;
    }

    /// <summary>Setzt die Schalter + Staffel-Liste atomar; liefert den neuen Stand
    /// (null unbekannt). Die Liste MUSS bereits normalisiert/validiert sein.</summary>
    public Task<OrgSettings?> UpdateAsync(
        bool testMode, bool remindersEnabled, IReadOnlyList<int> leadDaysList, int defaultWeeklyCapacity,
        int quoteTaxRatePercent, bool smallBusiness, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var arr = leadDaysList.ToArray();
            var affected = await ctx.Organizations
                .Where(o => o.Id == tenant.RequiredOrganizationId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.ExternalMailTestMode, testMode)
                    .SetProperty(o => o.ExternalRemindersEnabled, remindersEnabled)
                    .SetProperty(o => o.ReminderLeadDaysList, arr)
                    .SetProperty(o => o.DefaultWeeklyCapacity, defaultWeeklyCapacity)
                    .SetProperty(o => o.QuoteTaxRatePercent, quoteTaxRatePercent)
                    .SetProperty(o => o.SmallBusiness, smallBusiness), ct);
            if (affected == 0) return null;
            return new OrgSettings(testMode, remindersEnabled, arr, defaultWeeklyCapacity,
                quoteTaxRatePercent, smallBusiness);
        }, ct);
}
