using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Adapters;

/// <summary>
/// B4: EF-Adapter für IDefectPort (AP 7.4, Verkaufschancen-Pipeline).
/// Offene Pipeline = Status open ODER quoted (done/dismissed sind raus) —
/// die Priorisierung/Sortierung bleibt bewusst im DefectService (getestet).
/// </summary>
public sealed class DefectEfAdapter(WmDbContext ctx) : IDefectPort
{
    public Task<IReadOnlyList<DefectService.Opportunity>> GetOpenOpportunitiesAsync(
        CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<DefectService.Opportunity>>(async () =>
            await ctx.Defects.AsNoTracking()
                .Where(d => d.Status == DefectStatus.Open || d.Status == DefectStatus.Quoted)
                .Select(d => new DefectService.Opportunity(
                    d.Id, d.ProtocolId, d.Description, d.Severity, d.RepairRecommended, d.Status))
                .ToListAsync(ct), ct);

    public Task<DefectStatus?> GetStatusAsync(Guid defectId, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.Defects.AsNoTracking()
            .Where(d => d.Id == defectId)
            .Select(d => (DefectStatus?)d.Status)
            .SingleOrDefaultAsync(ct), ct);

    public Task UpdateStatusAsync(Guid defectId, DefectStatus target, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var updated = await ctx.Defects
                .Where(d => d.Id == defectId)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, target), ct);
            if (updated == 0)
                throw new DefectNotFoundException(defectId);
        }, ct);
}
