using Microsoft.EntityFrameworkCore;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Persistence;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Repositories;

/// <summary>
/// ADR-0051 (④a) — Büro-Sicht „Techniker": je aktivem Techniker Auslastung, zugeordnete
/// Kunden und vergangene/kommende Termine. Reiner Lesezugriff im Tenant-Scope; die
/// Zählregeln liegen zentral in <see cref="TechnicianWorkload"/>, hier nur der Datenzugriff.
/// </summary>
public sealed class TechnicianOverviewRepository(WmDbContext ctx, IClock clock)
{
    public Task<IReadOnlyList<TechnicianOverview>> GetAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<TechnicianOverview>>(async () =>
        {
            var technicians = await ctx.Users.AsNoTracking()
                .Where(u => u.Role == UserRole.Technician && u.IsActive)
                .OrderBy(u => u.DisplayName)
                .Select(u => new { u.Id, u.DisplayName })
                .ToListAsync(ct);

            if (technicians.Count == 0)
                return [];

            // Grobfilter: zugewiesene Aufgaben, die entweder noch offen sind ODER einen
            // Termin im jüngeren Vergangenheits-/Zukunftsfenster tragen (begrenzt die Menge;
            // die Kategorisierung macht TechnicianWorkload.Compute).
            var cutoff = new DateTimeOffset(
                clock.Today.AddDays(-30).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

            var rows = await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                where t.AssignedUserId != null
                      && (WmOpen.Contains(t.Status) || (t.ScheduledStart != null && t.ScheduledStart >= cutoff))
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
                where c.DeletedAt == null
                select new AssignedTaskRow(
                    t.AssignedUserId!.Value, t.Id, t.ScheduledStart,
                    c.DisplayName, a.Label, pr.City ?? "", t.Status)
            ).ToListAsync(ct);

            var overview = TechnicianWorkload.Compute(
                technicians.Select(u => (u.Id, u.DisplayName)).ToList(), rows, clock.Today);

            // ADR-0052 (④b): ungelesene Nachrichten VOM Techniker (fürs Büro-Badge).
            var unread = await ctx.TechnicianMessages.AsNoTracking()
                .Where(m => m.SenderUserId == m.TechnicianId && m.ReadAt == null)
                .GroupBy(m => m.TechnicianId)
                .Select(g => new { TechnicianId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.TechnicianId, x => x.Count, ct);

            return unread.Count == 0
                ? overview
                : overview.Select(o => o with
                {
                    UnreadCount = unread.TryGetValue(o.Id, out var n) ? n : 0,
                }).ToList();
        }, ct);

    // Offene Status als Array-Konstante für die EF-Übersetzung (Contains → IN (...)).
    private static readonly TaskStatus[] WmOpen =
        [TaskStatus.Due, TaskStatus.Scheduled, TaskStatus.Confirmed, TaskStatus.InProgress, TaskStatus.Postponed];
}
