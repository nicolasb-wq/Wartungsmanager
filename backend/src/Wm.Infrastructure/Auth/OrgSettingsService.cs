using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Auth;

/// <summary>Versand-Einstellungen der eigenen Org (D4/AP 6.2). external_mail_test_mode
/// ist der Sicherheits-Schalter für den Pilotbetrieb: solange AN, gehen externe
/// Erinnerungen an die Betriebsadresse statt an Kunden.</summary>
public sealed record OrgSettings(
    bool ExternalMailTestMode, bool ExternalRemindersEnabled, int ReminderLeadDays);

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
                o.ExternalMailTestMode, o.ExternalRemindersEnabled, o.ReminderLeadDays))
            .Cast<OrgSettings?>()
            .SingleOrDefaultAsync(ct), ct);

    /// <summary>Setzt die drei Schalter atomar; liefert den neuen Stand (null unbekannt).</summary>
    public Task<OrgSettings?> UpdateAsync(
        bool testMode, bool remindersEnabled, int leadDays, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var affected = await ctx.Organizations
                .Where(o => o.Id == tenant.RequiredOrganizationId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.ExternalMailTestMode, testMode)
                    .SetProperty(o => o.ExternalRemindersEnabled, remindersEnabled)
                    .SetProperty(o => o.ReminderLeadDays, leadDays), ct);
            if (affected == 0) return null;
            return new OrgSettings(testMode, remindersEnabled, leadDays);
        }, ct);
}
