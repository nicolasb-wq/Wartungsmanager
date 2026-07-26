namespace Wm.Domain.Common;

/// <summary>
/// Der Kalendertag-Begriff der Anwendung (Prüfbefund P-01).
///
/// Fachlich ist „ein Tag" für einen deutschen Handwerksbetrieb IMMER der lokale Kalendertag in
/// Europe/Berlin — nie der UTC-Tag. Das ist eine Fachregel, keine Infrastruktur-Entscheidung,
/// deshalb steht sie hier in der Domäne und nicht im Adapter.
///
/// Vorher gab es ZWEI Maßstäbe nebeneinander: „heute" kam bereits berlin-lokal herein
/// (<c>WmTime.Today()</c>, Review-Fix F5), Termin-Zeitpunkte wurden aber mit
/// <c>DateOnly.FromDateTime(x.UtcDateTime)</c> auf den UTC-Tag abgebildet. Ein Termin am 15.07.
/// um 00:30 Berliner Zeit ist in UTC der 14.07. 22:30 — er galt damit als „gestern" und rutschte
/// aus „kommend"/„nächste 7 Tage" heraus. Fehlerfenster: lokal 00:00–01:59 (Sommer) bzw.
/// 00:00–00:59 (Winter).
///
/// Fällt die Zeitzonendatenbank aus (fehlendes tzdata), wird auf UTC zurückgefallen — dann gilt
/// wieder das alte Verhalten, aber es stürzt nichts ab.
/// </summary>
public static class WmZone
{
    private static readonly TimeZoneInfo Berlin = Resolve();

    private static TimeZoneInfo Resolve()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"); }
        catch { return TimeZoneInfo.Utc; }
    }

    /// <summary>Der lokale (Berliner) Kalendertag, auf den dieser Zeitpunkt fällt.</summary>
    public static DateOnly LocalDate(DateTimeOffset instant)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Berlin).DateTime);

    /// <summary>Heutiges Datum in Europe/Berlin.</summary>
    public static DateOnly Today() => LocalDate(DateTimeOffset.UtcNow);
}
