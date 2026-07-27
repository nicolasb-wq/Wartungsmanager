using Microsoft.EntityFrameworkCore;
using Wm.Domain.Identity;
using Wm.Infrastructure.Persistence;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Repositories;

/// <summary>Denormalisierte Aufgabenzeile fürs Büro (Vertrag §5 TaskDto).</summary>
public sealed record TaskRow(
    Guid Id, string AssetLabel, string CustomerName, string PostalCode, string City,
    TaskStatus Status, DateOnly DueFrom, DateOnly DueUntil, Guid? TechnicianId,
    DateTimeOffset? ScheduledStart, DateTimeOffset? ScheduledEnd,
    DateOnly? CustomerRequestedDate);

public sealed record TechnicianRow(Guid Id, string Name);

/// <summary>
/// B6 — Lesezugriffe für Aufgabenliste + Techniker (Vertrag §5). Join
/// Task→Plan→Anlage→Objekt→Kunde liefert die Anzeigefelder; gelöschte Kunden
/// werden per WHERE ausgeblendet (kein soft-gelöschter Datensatz nach außen).
/// </summary>
public sealed class TaskQueryRepository(WmDbContext ctx)
{
    /// <summary>
    /// Z-5 — alle bereits verschickten Verschiebe-Links dieser Aufgabe ungültig machen.
    /// Setzt das Wasserzeichen auf JETZT; danach gilt nur noch ein Link, der später
    /// ausgestellt wurde. Läuft im Tenant-Scope (RLS + Query-Filter), eine fremde Aufgabe
    /// ist damit schlicht nicht sichtbar ⇒ 0 betroffene Zeilen ⇒ false ⇒ 404.
    /// </summary>
    public Task<bool> RevokeRescheduleLinksAsync(Guid taskId, DateTimeOffset now, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
            await ctx.MaintenanceTasks.Where(t => t.Id == taskId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RescheduleRevokedBefore, now), ct) > 0, ct);

    // Zwischenschritt bewusst als ANONYMER Typ (new { t, a, pr, c }): nur den
    // durchschaut EF für Filter/Sort. Ein benannter Record als Zwischentyp bricht
    // die Übersetzung (500-Befund) — die Projektion auf TaskRow kommt zuletzt.
    public Task<IReadOnlyList<TaskRow>> ListAsync(
        TaskStatus? status, int? year, int? month, string? postalCodePrefix,
        CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<TaskRow>>(async () =>
        {
            var q = from t in ctx.MaintenanceTasks.AsNoTracking()
                    join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                    join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                    join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                    join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
                    where c.DeletedAt == null
                    select new { t, a, pr, c };

            if (status is { } s) q = q.Where(x => x.t.Status == s);
            if (year is { } y && month is { } m)
                q = q.Where(x => x.t.DueFrom.Year == y && x.t.DueFrom.Month == m);
            if (!string.IsNullOrEmpty(postalCodePrefix))
                q = q.Where(x => x.pr.PostalCode != null && x.pr.PostalCode.StartsWith(postalCodePrefix));

            return await q
                .OrderBy(x => x.t.DueFrom).ThenBy(x => x.c.DisplayName)
                .Select(x => new TaskRow(
                    x.t.Id, x.a.Label, x.c.DisplayName, x.pr.PostalCode ?? "", x.pr.City ?? "",
                    x.t.Status, x.t.DueFrom, x.t.DueUntil, x.t.AssignedUserId,
                    x.t.ScheduledStart, x.t.ScheduledEnd, x.t.CustomerRequestedDate))
                .ToListAsync(ct);
        }, ct);

    public Task<TaskRow?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(() => (
            from t in ctx.MaintenanceTasks.AsNoTracking()
            join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
            join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
            join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
            join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
            where c.DeletedAt == null && t.Id == id
            select new TaskRow(
                t.Id, a.Label, c.DisplayName, pr.PostalCode ?? "", pr.City ?? "",
                t.Status, t.DueFrom, t.DueUntil, t.AssignedUserId,
                t.ScheduledStart, t.ScheduledEnd, t.CustomerRequestedDate)
        ).SingleOrDefaultAsync(ct), ct);

    public Task<IReadOnlyList<TechnicianRow>> TechniciansAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<TechnicianRow>>(async () => await ctx.Users.AsNoTracking()
            .Where(u => u.Role == UserRole.Technician && u.IsActive)
            .OrderBy(u => u.DisplayName)
            .Select(u => new TechnicianRow(u.Id, u.DisplayName))
            .ToListAsync(ct), ct);

    public Task<bool> TechnicianExistsAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.Users
            .AnyAsync(u => u.Id == id && u.Role == UserRole.Technician && u.IsActive, ct), ct);
}
