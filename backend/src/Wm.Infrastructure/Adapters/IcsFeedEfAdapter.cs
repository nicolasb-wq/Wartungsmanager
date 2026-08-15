using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Adapters;

/// <summary>
/// B4: EF-Adapter für IIcsFeedPort (AP 5.3, SICHERHEITSKRITISCH).
///
/// Der Feed läuft OHNE Login und damit OHNE Tenant-Kontext. Portvertrag:
/// GetFeedUserAsync darf org-übergreifend GENAU EINEN User suchen und MUSS den
/// Tenant-Scope danach aus diesem User ableiten. Umsetzung:
///  * feed_user_lookup-Policy (Migration 010) gibt exakt die Zeile frei, deren
///    id im transaktionslokalen GUC app.feed_user steht.
///  * Zusätzlich wird app.current_org auf die Null-UUID gesetzt: Die
///    tenant_isolation-Policy wird per OR mitausgewertet und würde bei
///    fehlendem GUC werfen — die Null-UUID neutralisiert sie (matcht nie).
///  * Bei Treffer wird tenant.OrganizationId auf die Org des Users gesetzt —
///    ALLE Folgeaufrufe (GetUpcomingEvents) laufen strikt in dessen Scope.
/// </summary>
public sealed class IcsFeedEfAdapter(WmDbContext ctx, ITenantContext tenant, IClock clock)
    : IIcsFeedPort
{
    public Task<FeedUser?> GetFeedUserAsync(Guid userId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            await ctx.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT set_config('app.current_org', '00000000-0000-0000-0000-000000000000', true),
                       set_config('app.feed_user', {userId.ToString()}, true)
                """, ct);

            // IgnoreQueryFilters: der EF-Tenant-Filter würde ohne Kontext werfen —
            // die DB-Policies (feed_user_lookup) begrenzen hier die Sichtbarkeit.
            var user = await ctx.Users.AsNoTracking().IgnoreQueryFilters()
                .Where(u => u.Id == userId && u.IsActive)
                .Select(u => new { u.Id, u.OrganizationId, u.DisplayName, u.IcsTokenVersion })
                .SingleOrDefaultAsync(ct);
            if (user is null)
                return null;

            tenant.OrganizationId = user.OrganizationId;   // Portvertrag: Scope aus Token-User
            return new FeedUser(user.Id, user.DisplayName, user.IcsTokenVersion);
        }, ct);

    public Task<IReadOnlyList<IcsCalendar.IcsEvent>> GetUpcomingEventsAsync(
        Guid userId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<IcsCalendar.IcsEvent>>(async () =>
        {
            // Läuft im (von GetFeedUserAsync gesetzten) Tenant-Scope. Strikt
            // user-gebunden: nur Einsätze, die diesem Techniker zugewiesen sind.
            // Tagesbeginn in BERLIN (P-01), nicht UTC-Mitternacht: clock.Today ist bereits der
            // Berliner Kalendertag; mit TimeSpan.Zero begann das Fenster erst um 01:00/02:00
            // Berliner Zeit. Ein Termin des heutigen Tages zwischen 00:00 und 02:00 lag davor
            // und verschwand aus dem Kalender-Abo des Technikers.
            var cutoff = Wm.Infrastructure.Common.WmTime.DayStartUtc(clock.Today);

            var rows = await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
                where t.AssignedUserId == userId
                      && (t.Status == TaskStatus.Scheduled || t.Status == TaskStatus.Confirmed)
                      && t.ScheduledStart != null && t.ScheduledEnd != null
                      && t.ScheduledStart >= cutoff
                orderby t.ScheduledStart
                select new
                {
                    t.Id, t.ScheduledStart, t.ScheduledEnd,
                    AssetLabel = a.Label, c.DisplayName,
                    pr.Street, pr.PostalCode, pr.City,
                }
            ).ToListAsync(ct);

            return rows.Select(r => new IcsCalendar.IcsEvent(
                Uid: r.Id,
                Summary: $"Wartung: {r.AssetLabel} — {r.DisplayName}",
                Location: FormatLocation(r.Street, r.PostalCode, r.City),
                Description: null,
                StartUtc: r.ScheduledStart!.Value.ToUniversalTime(),
                EndUtc: r.ScheduledEnd!.Value.ToUniversalTime())).ToList();
        }, ct);

    private static string? FormatLocation(string? street, string? plz, string? city)
    {
        var cityLine = string.Join(" ", new[] { plz, city }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var parts = new[] { street, cityLine }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        return parts.Length == 0 ? null : string.Join(", ", parts);
    }
}
