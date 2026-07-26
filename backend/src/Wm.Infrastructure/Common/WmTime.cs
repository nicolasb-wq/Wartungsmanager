namespace Wm.Infrastructure.Common;

/// <summary>
/// Zentrale „heute"-Bestimmung in Europe/Berlin (Review-Fix F5). Prüffristen, Fälligkeiten,
/// Rechnungs-/Abrechnungsdaten und Überfällig-Vergleiche sind lokale Kalendertage — nicht UTC. Vorher
/// nutzten mehrere Stellen <c>DateOnly.FromDateTime(DateTime.UtcNow)</c>, wodurch zwischen 00:00 und
/// ~02:00 Berliner Zeit das Datum um einen Tag falsch war (Rechnung einen Tag zu früh datiert/fällig,
/// Überfällig-/Mahn-/Auslauf-Grenzen um einen Tag verschoben). Hier EINMAL korrekt umgerechnet.
/// Fällt die Zeitzone (fehlendes tzdata) aus, wird auf UTC zurückgefallen — schlimmstenfalls das
/// bisherige Verhalten, nie ein Crash.
/// </summary>
public static class WmTime
{
    private static readonly TimeZoneInfo Berlin = Resolve();

    private static TimeZoneInfo Resolve()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch { return TimeZoneInfo.Utc; }
    }

    /// <summary>Heutiges Datum in Europe/Berlin.</summary>
    public static DateOnly Today()
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Berlin).DateTime);
}
