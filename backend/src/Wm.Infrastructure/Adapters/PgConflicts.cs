using Microsoft.EntityFrameworkCore;

namespace Wm.Infrastructure.Adapters;

/// <summary>
/// Erkennung der DB-Konfliktnetze, auf die mehrere Adapter reagieren müssen. Bewusst EINE
/// Stelle: die Bedingung hängt am konkreten Constraint-Namen aus der Migration, und zwei
/// Kopien davon laufen erfahrungsgemäß auseinander, sobald ein Constraint umbenannt wird.
/// </summary>
internal static class PgConflicts
{
    /// <summary>
    /// Doppelbuchung eines Technikers: EXCLUDE-Constraint aus Migration 020
    /// (<c>ex_task_technician_no_overlap</c>). Die Ausnahme kommt je nach Schreibweg als
    /// <see cref="Npgsql.PostgresException"/> oder darin verpackt als
    /// <see cref="DbUpdateException"/> — beide Formen werden erkannt.
    /// </summary>
    public static bool IsTechnicianOverlap(Exception ex)
    {
        var pg = ex as Npgsql.PostgresException
                 ?? (ex as DbUpdateException)?.InnerException as Npgsql.PostgresException;
        return pg is { SqlState: "23P01" }   // exclusion_violation
            && pg.ConstraintName == "ex_task_technician_no_overlap";
    }
}
