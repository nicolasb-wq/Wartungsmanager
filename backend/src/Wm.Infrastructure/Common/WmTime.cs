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
/// <remarks>
/// Prüfbefund P-01: Die Zeitzonen-Logik liegt inzwischen in <see cref="Wm.Domain.Common.WmZone"/>,
/// weil auch die Domäne (WeeklyDigest, TechnicianWorkload) Termin-Zeitpunkte auf Kalendertage
/// abbilden muss und dafür DENSELBEN Maßstab braucht. Hier bleibt nur die Weiterleitung, damit die
/// bestehenden Aufrufer unverändert bleiben — es gibt jetzt genau EINE Zeitzonen-Quelle.
/// </remarks>
public static class WmTime
{
    /// <summary>Heutiges Datum in Europe/Berlin.</summary>
    public static DateOnly Today() => Wm.Domain.Common.WmZone.Today();

    /// <summary>Der lokale (Berliner) Kalendertag, auf den dieser Zeitpunkt fällt.</summary>
    public static DateOnly LocalDate(DateTimeOffset instant) => Wm.Domain.Common.WmZone.LocalDate(instant);

    /// <summary>UTC-Beginn des Berliner Kalenderjahres (für Jahres-Filter auf UTC-Zeitpunkte).</summary>
    public static DateTimeOffset YearStartUtc(int year) => Wm.Domain.Common.WmZone.YearStartUtc(year);

    /// <summary>UTC-Beginn des Berliner Kalendertags (für „seit Tagesbeginn"-Filter auf UTC-Zeitpunkte).</summary>
    public static DateTimeOffset DayStartUtc(DateOnly day) => Wm.Domain.Common.WmZone.DayStartUtc(day);
}
