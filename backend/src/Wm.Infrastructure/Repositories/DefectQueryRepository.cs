using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>Anzeigezeile einer Verkaufschance (Vertrag §7 DefectRow). HasPhoto
/// signalisiert ein hinterlegtes Mangelfoto, ohne die (potenziell große)
/// Data-URL in die Liste zu ziehen (ADR-0012) — das Foto selbst steht im
/// Protokoll und im PDF.</summary>
public sealed record DefectRow(
    Guid Id, Guid ProtocolId, string AssetLabel, string CustomerName,
    string Description, DefectSeverity Severity, bool RepairRecommended, DefectStatus Status,
    bool HasPhoto);

/// <summary>
/// B6 §7 — Anzeigefelder (Anlage/Kunde) zu Mängeln. Die Priorisierung/Sortierung
/// bleibt im DefectService (Domäne, getestet); dieses Repo liefert nur die
/// Join-Felder, die der Service nicht kennt.
/// </summary>
public sealed class DefectQueryRepository(WmDbContext ctx)
{
    public Task<IReadOnlyDictionary<Guid, (string AssetLabel, string CustomerName, bool HasPhoto)>> LabelsForAsync(
        IReadOnlyList<Guid> defectIds, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyDictionary<Guid, (string, string, bool)>>(async () =>
        {
            var rows = await (
                from d in ctx.Defects.AsNoTracking()
                join pr in ctx.Protocols.AsNoTracking() on d.ProtocolId equals pr.Id
                join t in ctx.MaintenanceTasks.AsNoTracking() on pr.TaskId equals t.Id
                join pl in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals pl.Id
                join a in ctx.Assets.AsNoTracking() on pl.AssetId equals a.Id
                join prop in ctx.Properties.AsNoTracking() on a.PropertyId equals prop.Id
                join c in ctx.Customers.AsNoTracking() on prop.CustomerId equals c.Id
                where defectIds.Contains(d.Id)
                // Nur das FLAG (mind. ein Foto vorhanden), nicht die Bilder selbst
                // (025: Fotos hängen am geteilten Prüfpunkt, protocol_photo.protocol_item_id).
                select new { d.Id, a.Label, c.DisplayName,
                    HasPhoto = d.ProtocolItemId != null
                        && ctx.ProtocolPhotos.Any(p => p.ProtocolItemId == d.ProtocolItemId) }
            ).ToListAsync(ct);
            return rows.ToDictionary(x => x.Id, x => (x.Label, x.DisplayName, x.HasPhoto));
        }, ct);

    public Task<DefectRow?> GetRowAsync(Guid defectId, CancellationToken ct = default)
        => ctx.InTxAsync(() => (
            from d in ctx.Defects.AsNoTracking()
            join pr in ctx.Protocols.AsNoTracking() on d.ProtocolId equals pr.Id
            join t in ctx.MaintenanceTasks.AsNoTracking() on pr.TaskId equals t.Id
            join pl in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals pl.Id
            join a in ctx.Assets.AsNoTracking() on pl.AssetId equals a.Id
            join prop in ctx.Properties.AsNoTracking() on a.PropertyId equals prop.Id
            join c in ctx.Customers.AsNoTracking() on prop.CustomerId equals c.Id
            where d.Id == defectId
            select new DefectRow(
                d.Id, d.ProtocolId, a.Label, c.DisplayName,
                d.Description, d.Severity, d.RepairRecommended, d.Status,
                d.ProtocolItemId != null
                    && ctx.ProtocolPhotos.Any(p => p.ProtocolItemId == d.ProtocolItemId))
        ).SingleOrDefaultAsync(ct), ct);
}
