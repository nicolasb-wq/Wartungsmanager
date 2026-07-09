using System.Security.Cryptography;
using System.Text;

namespace Wm.Domain.Maintenance;

/// <summary>
/// AP 5.3 Schritt 3: ICS-Feed pro Techniker.
/// Pure Erzeugung eines iCalendar-Dokuments (RFC 5545). Die Klassiker, die hier
/// explizit behandelt und getestet werden:
///  * Zeilen-Folding: Zeilen > 75 OKTETTE (Bytes, nicht Zeichen!) müssen mit
///    CRLF + Leerzeichen umgebrochen werden — wichtig bei Umlauten (2 Bytes)
///  * TEXT-Escaping: Backslash, Semikolon, Komma, Zeilenumbruch
///  * Zeiten als UTC mit 'Z'-Suffix (Plan-Stolperfalle: mit echtem Outlook/Google
///    testen — hier abgesichert: Format + Struktur; Praxistest bleibt AP-5.3-DoD)
///  * CRLF als Zeilenende (Pflicht laut RFC)
/// </summary>
public static class IcsCalendar
{
    public sealed record IcsEvent(
        Guid Uid,
        string Summary,
        string? Location,
        string? Description,
        DateTimeOffset StartUtc,
        DateTimeOffset EndUtc);

    public static string Build(string calendarName, IEnumerable<IcsEvent> events,
        DateTimeOffset generatedAtUtc)
    {
        var sb = new StringBuilder();
        void Line(string content) => sb.Append(Fold(content)).Append("\r\n");

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Wartungsmanager//DE");
        Line("CALSCALE:GREGORIAN");
        Line("METHOD:PUBLISH");
        Line($"X-WR-CALNAME:{Escape(calendarName)}");

        foreach (var e in events)
        {
            Line("BEGIN:VEVENT");
            Line($"UID:{e.Uid}@wartungsmanager");
            Line($"DTSTAMP:{FormatUtc(generatedAtUtc)}");
            Line($"DTSTART:{FormatUtc(e.StartUtc)}");
            Line($"DTEND:{FormatUtc(e.EndUtc)}");
            Line($"SUMMARY:{Escape(e.Summary)}");
            if (!string.IsNullOrWhiteSpace(e.Location)) Line($"LOCATION:{Escape(e.Location)}");
            if (!string.IsNullOrWhiteSpace(e.Description)) Line($"DESCRIPTION:{Escape(e.Description)}");
            Line("END:VEVENT");
        }
        Line("END:VCALENDAR");
        return sb.ToString();
    }

    internal static string FormatUtc(DateTimeOffset t)
        => t.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'");

    /// <summary>RFC 5545 §3.3.11 TEXT-Escaping.</summary>
    internal static string Escape(string s) => s
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n")
        .Replace("\r", "\\n");   // Review-Befund: einsames CR (ohne LF) blieb zuvor
                                 // roh im Output — ein nacktes Steuerzeichen macht die
                                 // ICS-Datei ungültig und kann Zeilenstruktur zerstören.

    /// <summary>
    /// RFC 5545 §3.1 Folding: max. 75 Oktette pro Zeile, Fortsetzung mit " ".
    /// Bricht an Byte-, nie an falschen UTF-8-Grenzen (Umlaut-sicher).
    /// </summary>
    internal static string Fold(string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line);
        if (bytes.Length <= 75) return line;

        var sb = new StringBuilder();
        int pos = 0;
        bool first = true;
        while (pos < bytes.Length)
        {
            int budget = first ? 75 : 74;   // Folgezeilen: 1 Oktett fürs führende Leerzeichen
            int take = Math.Min(budget, bytes.Length - pos);
            // Nicht mitten in einer UTF-8-Sequenz schneiden (Continuation-Bytes 10xxxxxx)
            while (take > 0 && pos + take < bytes.Length && (bytes[pos + take] & 0b1100_0000) == 0b1000_0000)
                take--;
            if (!first) sb.Append("\r\n ");
            sb.Append(Encoding.UTF8.GetString(bytes, pos, take));
            pos += take;
            first = false;
        }
        return sb.ToString();
    }
}

/// <summary>
/// AP 5.3: signierter Feed-Token für die ICS-URL (Kalender-Apps können sich nicht
/// einloggen!). HMAC-SHA256 über (userId, tokenVersion) — Widerruf = tokenVersion
/// in der DB hochzählen, alle alten URLs werden ungültig. Kein JWT nötig.
/// </summary>
public static class IcsFeedToken
{
    public static string Create(Guid userId, int tokenVersion, byte[] secret)
    {
        var payload = $"{userId:N}.{tokenVersion}";
        var sig = Sign(payload, secret);
        return $"{payload}.{sig}";
    }

    public static bool TryValidate(string token, byte[] secret,
        out Guid userId, out int tokenVersion)
    {
        userId = default; tokenVersion = 0;
        var parts = token.Split('.');
        if (parts.Length != 3) return false;
        if (!Guid.TryParseExact(parts[0], "N", out userId)) return false;
        if (!int.TryParse(parts[1], out tokenVersion)) return false;
        var expected = Sign($"{parts[0]}.{parts[1]}", secret);
        // Konstantzeit-Vergleich gegen Timing-Angriffe
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[2]));
    }

    private static string Sign(string payload, byte[] secret)
        => Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(payload)))
                  .ToLowerInvariant();
}
