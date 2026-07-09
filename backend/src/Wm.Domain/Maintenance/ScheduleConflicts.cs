namespace Wm.Domain.Maintenance;

/// <summary>
/// AP 5.3 Schritt 2: serverseitige Terminkonflikt-Prüfung beim Schedule.
/// Konvention: Zeitfenster sind HALBOFFEN [Start, Ende) — dadurch ist
/// "8:00–9:00" gefolgt von "9:00–10:00" KEIN Konflikt (Anschlusstermine sind
/// beim Techniker-Tag der Normalfall). Konflikt ⇒ API antwortet 409 mit
/// Details; UI bietet bewussten Override an.
/// </summary>
public static class ScheduleConflicts
{
    public sealed record Slot(Guid TaskId, Guid TechnicianId,
        DateTimeOffset Start, DateTimeOffset End);

    public sealed record Conflict(Guid ExistingTaskId,
        DateTimeOffset OverlapStart, DateTimeOffset OverlapEnd);

    /// <summary>Überlappung zweier halboffener Intervalle.</summary>
    public static bool Overlaps(DateTimeOffset aStart, DateTimeOffset aEnd,
                                DateTimeOffset bStart, DateTimeOffset bEnd)
        => aStart < bEnd && bStart < aEnd;

    public static IReadOnlyList<Conflict> FindConflicts(
        Slot requested, IEnumerable<Slot> existingForOrg)
    {
        if (requested.End <= requested.Start)
            throw new ArgumentException("Terminende muss nach dem Beginn liegen.");

        var conflicts = new List<Conflict>();
        foreach (var e in existingForOrg)
        {
            if (e.TechnicianId != requested.TechnicianId) continue;   // nur derselbe Techniker
            if (e.TaskId == requested.TaskId) continue;               // Umterminierung derselben Aufgabe
            if (!Overlaps(requested.Start, requested.End, e.Start, e.End)) continue;
            conflicts.Add(new Conflict(e.TaskId,
                requested.Start > e.Start ? requested.Start : e.Start,
                requested.End < e.End ? requested.End : e.End));
        }
        return conflicts;
    }
}
