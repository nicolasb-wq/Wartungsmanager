using Wm.Domain.Maintenance;

namespace Wm.Domain.Maintenance;

/// <summary>
/// AP 7.4: erlaubte Übergänge für Mängel-/Verkaufschancen-Status.
/// open → quoted (Angebot raus) → done (beauftragt/erledigt)
/// open/quoted → dismissed (Kunde will nicht / hinfällig)
/// done und dismissed sind terminal. Reaktivierung nur open→… (kein Zombie-Zyklus).
/// </summary>
public static class DefectStateMachine
{
    private static readonly IReadOnlyDictionary<DefectStatus, DefectStatus[]> Allowed =
        new Dictionary<DefectStatus, DefectStatus[]>
        {
            [DefectStatus.Open] = [DefectStatus.Quoted, DefectStatus.Dismissed],
            [DefectStatus.Quoted] = [DefectStatus.Done, DefectStatus.Dismissed, DefectStatus.Open],
            [DefectStatus.Done] = [],
            [DefectStatus.Dismissed] = [],
        };

    public static bool CanTransition(DefectStatus from, DefectStatus to)
        => Allowed.TryGetValue(from, out var t) && Array.IndexOf(t, to) >= 0;

    public static void EnsureTransition(DefectStatus from, DefectStatus to)
    {
        if (!CanTransition(from, to))
            throw new InvalidDefectTransitionException(from, to);
    }
}

public sealed class InvalidDefectTransitionException(DefectStatus from, DefectStatus to)
    : InvalidOperationException($"Mangel-Statusübergang {from} → {to} ist nicht erlaubt.")
{
    public DefectStatus From { get; } = from;
    public DefectStatus To { get; } = to;
}
