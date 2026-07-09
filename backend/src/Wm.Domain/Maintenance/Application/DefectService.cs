namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// AP 7.4: Mängel als Verkaufschancen. Liefert die offene Pipeline (nach
/// Schweregrad/Reparaturempfehlung priorisiert) und führt Statusübergänge über
/// die DefectStateMachine aus. Pure Sortier-/Aggregatlogik + Persistenz-Port.
/// </summary>
public sealed class DefectService(IDefectPort port)
{
    /// <summary>Eine Verkaufschance in der Büro-Pipeline.</summary>
    public sealed record Opportunity(
        Guid DefectId, Guid ProtocolId, string Description,
        DefectSeverity Severity, bool RepairRecommended, DefectStatus Status);

    public sealed record Pipeline(
        IReadOnlyList<Opportunity> Items, int HighCount, int RepairRecommendedCount)
    {
        public int OpenCount => Items.Count;
    }

    /// <summary>
    /// Offene Verkaufschancen, priorisiert: erst hoher Schweregrad, dann
    /// Reparatur-Empfehlung — die lukrativsten/dringlichsten zuerst. Nur Status
    /// 'open' und 'quoted' (done/dismissed sind aus der Pipeline raus).
    /// </summary>
    public async Task<Pipeline> GetOpenPipelineAsync(CancellationToken ct = default)
    {
        var all = await port.GetOpenOpportunitiesAsync(ct);
        var sorted = all
            .OrderByDescending(o => SeverityRank(o.Severity))
            .ThenByDescending(o => o.RepairRecommended)
            .ThenBy(o => o.Description, StringComparer.Ordinal)   // stabile Reihenfolge
            .ToList();
        return new Pipeline(sorted,
            HighCount: sorted.Count(o => o.Severity == DefectSeverity.High),
            RepairRecommendedCount: sorted.Count(o => o.RepairRecommended));
    }

    public async Task ChangeStatusAsync(Guid defectId, DefectStatus target, CancellationToken ct = default)
    {
        var current = await port.GetStatusAsync(defectId, ct)
            ?? throw new DefectNotFoundException(defectId);
        DefectStateMachine.EnsureTransition(current, target);
        await port.UpdateStatusAsync(defectId, target, ct);
    }

    private static int SeverityRank(DefectSeverity s) => s switch
    {
        DefectSeverity.High => 3,
        DefectSeverity.Medium => 2,
        DefectSeverity.Low => 1,
        _ => 0,
    };
}

public interface IDefectPort
{
    Task<IReadOnlyList<DefectService.Opportunity>> GetOpenOpportunitiesAsync(CancellationToken ct = default);
    Task<DefectStatus?> GetStatusAsync(Guid defectId, CancellationToken ct = default);
    Task UpdateStatusAsync(Guid defectId, DefectStatus target, CancellationToken ct = default);
}

public sealed class DefectNotFoundException(Guid id)
    : Exception($"Mangel {id} nicht gefunden (oder fremde Org — RLS).");
