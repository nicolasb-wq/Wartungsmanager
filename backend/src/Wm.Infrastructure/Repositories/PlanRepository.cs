using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>
/// B6 — CRUD-Adapter für Wartungspläne (Vertrag §4). Höchstens EIN Plan je
/// Anlage (Mock-Invariante). Die Task-Generierung/Recalc bleibt im
/// MaintenancePlanService (B4-Adapter) — dieses Repo macht nur die Plan-Zeile.
/// </summary>
public sealed class PlanRepository(WmDbContext ctx)
{
    public Task<MaintenancePlan?> GetActiveByAssetAsync(Guid assetId, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.MaintenancePlans.AsNoTracking()
            .SingleOrDefaultAsync(p => p.AssetId == assetId && p.IsActive, ct), ct);

    public Task<Guid?> GetIdByAssetAsync(Guid assetId, CancellationToken ct = default)
        => ctx.InTxAsync(async () => (await ctx.MaintenancePlans.AsNoTracking()
            .Where(p => p.AssetId == assetId)
            .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct)), ct);

    /// <summary>Alle aktiven Plan-Ids der aktuellen Org (B7-Generierungsjob).</summary>
    public Task<IReadOnlyList<Guid>> ActivePlanIdsAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Guid>>(async () => await ctx.MaintenancePlans.AsNoTracking()
            .Where(p => p.IsActive).Select(p => p.Id).ToListAsync(ct), ct);

    /// <summary>Upsert: reaktiviert/aktualisiert den Plan der Anlage oder legt ihn an.
    /// null ⇒ Anlage existiert nicht (oder fremde Org). Setzt isActive=true.</summary>
    public Task<MaintenancePlan?> UpsertAsync(
        Guid assetId, int intervalMonths, int? preferredMonth, DateOnly? lastCompletedOn,
        CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ctx.Assets.AnyAsync(a => a.Id == assetId, ct))
                return null;

            var plan = await ctx.MaintenancePlans.SingleOrDefaultAsync(p => p.AssetId == assetId, ct);
            if (plan is null)
            {
                plan = new MaintenancePlan { AssetId = assetId };
                ctx.MaintenancePlans.Add(plan);
            }
            plan.IntervalMonths = intervalMonths;
            plan.PreferredMonth = preferredMonth;
            plan.LastCompletedOn = lastCompletedOn;
            plan.IsActive = true;
            await ctx.SaveChangesAsync(ct);
            return (MaintenancePlan?)plan;
        }, ct);

    /// <summary>Deaktiviert den Plan der Anlage; liefert die planId (oder null, wenn keiner existiert).</summary>
    public Task<Guid?> DeactivateByAssetAsync(Guid assetId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var plan = await ctx.MaintenancePlans.SingleOrDefaultAsync(p => p.AssetId == assetId, ct);
            if (plan is null) return (Guid?)null;
            plan.IsActive = false;
            await ctx.SaveChangesAsync(ct);
            return plan.Id;
        }, ct);
}
