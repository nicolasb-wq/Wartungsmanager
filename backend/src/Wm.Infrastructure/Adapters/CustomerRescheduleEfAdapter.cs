using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Adapters;

/// <summary>
/// ADR-0049 — EF-Adapter für ICustomerReschedulePort (login-los, SICHERHEITSKRITISCH).
///
/// Muster wie der ICS-Feed (IcsFeedEfAdapter): der öffentliche Endpoint hat keinen
/// Tenant-Kontext. Ablauf in ZWEI getrennten Transaktionen (wichtig!):
///  1. Erst-Suche (LookupTaskOrgAsync): app.current_org = Null-UUID (neutralisiert
///     tenant_isolation, die sonst ohne GUC wirft) + app.reschedule_task = taskId (gibt via
///     reschedule_task_lookup-Policy GENAU die eine Aufgabe frei). Aufgabe org-übergreifend
///     lesen (IgnoreQueryFilters) → deren OrganizationId, dann tenant.OrganizationId := Org.
///     Die set_config-GUCs sind transaktionslokal (is_local) und enden mit dieser Tx.
///  2. Anzeige/Aktualisierung in EINER NEUEN Transaktion: Der TenantTransactionInterceptor
///     setzt beim Tx-Start app.current_org = die gefundene Org (tenant.OrganizationId ist jetzt
///     gesetzt). Erst dadurch sind die JOIN-Tabellen (Plan/Anlage/Objekt/Kunde/Org) unter
///     tenant_isolation sichtbar. Liefe alles in EINER Tx, bliebe app.current_org die Null-UUID
///     und die JOINs kämen (fail-closed) leer zurück ⇒ 404 trotz gültigem Token.
/// </summary>
public sealed class CustomerRescheduleEfAdapter(WmDbContext ctx, ITenantContext tenant)
    : ICustomerReschedulePort
{
    /// <summary>Tx 1 — login-lose Erst-Suche der Org (reschedule_task_lookup-Policy).
    /// Setzt bei Treffer tenant.OrganizationId, sodass die NÄCHSTE Transaktion im Org-Scope läuft.</summary>
    private Task<Guid?> LookupTaskOrgAsync(Guid taskId, CancellationToken ct)
        => ctx.InTxAsync(async () =>
        {
            await ctx.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT set_config('app.current_org', '00000000-0000-0000-0000-000000000000', true),
                       set_config('app.reschedule_task', {taskId.ToString()}, true)
                """, ct);
            var orgId = await ctx.MaintenanceTasks.AsNoTracking().IgnoreQueryFilters()
                .Where(t => t.Id == taskId)
                .Select(t => (Guid?)t.OrganizationId)
                .SingleOrDefaultAsync(ct);
            if (orgId is { } org) tenant.OrganizationId = org;   // Scope aus der gefundenen Org
            return orgId;
        }, ct);

    public async Task<RescheduleView?> GetViewAsync(Guid taskId, CancellationToken ct = default)
    {
        if (await LookupTaskOrgAsync(taskId, ct) is null) return null;

        // Tx 2 — jetzt im Org-Scope (Interceptor bei Tx-Start): Anzeigedaten strikt dieser Org.
        return await ctx.InTxAsync(async () =>
            await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
                join o in ctx.Organizations.AsNoTracking() on t.OrganizationId equals o.Id
                where t.Id == taskId
                select new RescheduleView(
                    c.DisplayName, a.Label, t.Status, t.DueFrom, t.DueUntil,
                    t.ScheduledStart, o.Name, t.CustomerRequestedDate,
                    o.LegalImpressum, o.LegalDatenschutz,
                    t.RescheduleRevokedBefore)   // Z-5: Widerrufs-Wasserzeichen
            ).SingleOrDefaultAsync(ct), ct);
    }

    public async Task<IReadOnlyList<DateOnly>> GetNearbyDaysAsync(
        Guid taskId, DateOnly fromInclusive, DateOnly toInclusive, int max, CancellationToken ct = default)
    {
        if (await LookupTaskOrgAsync(taskId, ct) is null) return [];

        // Tx 2 — im Org-Scope. PLZ-Region der Aufgabe bestimmen, dann Tage mit bereits
        // geplanten Techniker-Terminen (terminiert/bestätigt) in derselben Region finden.
        return await ctx.InTxAsync<IReadOnlyList<DateOnly>>(async () =>
        {
            var ownPlz = await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                where t.Id == taskId
                select pr.PostalCode).SingleOrDefaultAsync(ct);

            var region = PlzProximity.RegionOf(ownPlz);
            if (region is null) return [];

            // Fenster [from, to] als UTC-Grenzen der BERLINER Kalendertage (P-01). Die Grenzen
            // kommen als Kalendertage herein (Fälligkeitsfenster der Aufgabe bzw. „ab heute");
            // Termine liegen als UTC-Zeitpunkte in der DB. Der frühere Kommentar behauptete, der
            // „Tag" werde app-weit aus dem UTC-Zeitpunkt abgeleitet — das gilt seit P-01 nicht
            // mehr (WmZone.LocalDate/Today rechnen in Europe/Berlin). Mit UTC-Mitternacht war das
            // Vorschlagsfenster um ein bis zwei Stunden verschoben.
            var fromUtc = Wm.Infrastructure.Common.WmTime.DayStartUtc(fromInclusive);
            var toUtcExcl = Wm.Infrastructure.Common.WmTime.DayStartUtc(toInclusive.AddDays(1));

            // Grobfilter in der DB: gleiche Leitregion (2-stellig). Die feinere Stufe
            // (3-stellig) rechnet PlzProximity.Tier je Kandidat in-memory (C3, ADR-0058).
            var candidates = await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                where t.Id != taskId
                      && (t.Status == TaskStatus.Scheduled || t.Status == TaskStatus.Confirmed)
                      && t.ScheduledStart != null
                      && t.ScheduledStart >= fromUtc && t.ScheduledStart < toUtcExcl
                      && pr.PostalCode != null && pr.PostalCode.StartsWith(region)
                select new { pr.PostalCode, Start = t.ScheduledStart!.Value }).ToListAsync(ct);

            // Je Tag die BESTE Nähe-Stufe (0 = 3-stellig, 1 = 2-stellig). Auswahl nach
            // (Stufe, Datum) ⇒ 3-stellig-nahe Tage zuerst, mit 2-stellig-nahen aufgefüllt;
            // die AUSGEWÄHLTEN Tage dann chronologisch fürs Anzeigen.
            return candidates
                // P-01: lokaler (Berliner) Kalendertag — derselbe Maßstab wie „heute" (WmTime.Today).
                .Select(x => (Day: Wm.Infrastructure.Common.WmTime.LocalDate(x.Start),
                              Tier: PlzProximity.Tier(ownPlz, x.PostalCode)))
                .Where(x => x.Tier is not null)
                .GroupBy(x => x.Day)
                .Select(g => (Day: g.Key, Best: g.Min(x => x.Tier!.Value)))
                .OrderBy(x => x.Best).ThenBy(x => x.Day)
                .Take(max)
                .Select(x => x.Day)
                .OrderBy(d => d)
                .ToList();
        }, ct);
    }

    public async Task<bool> SetRequestedDateAsync(Guid taskId, DateOnly date, CancellationToken ct = default)
    {
        if (await LookupTaskOrgAsync(taskId, ct) is null) return false;

        // Tx 2 — im Org-Scope aktualisieren (tenant_isolation) — nur die zwei Wunsch-Spalten.
        return await ctx.InTxAsync(async () =>
        {
            var affected = await ctx.MaintenanceTasks
                .Where(t => t.Id == taskId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.CustomerRequestedDate, date)
                    .SetProperty(t => t.CustomerRequestedAt, DateTimeOffset.UtcNow), ct);
            return affected > 0;
        }, ct);
    }
}
