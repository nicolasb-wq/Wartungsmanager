using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Wm.Domain.Maintenance;

/// <summary>
/// AP 7.3 Schritt 3: Revisionsnachweis — SHA-256 über ein KANONISCHES JSON der
/// Protokoll-Items. Kanonisch heißt: gleicher Inhalt ⇒ byte-identisches JSON,
/// unabhängig davon, in welcher Reihenfolge oder Locale die Daten ankamen.
/// Regeln (jede einzeln getestet):
///  * Items sortiert nach Position (nicht Einfüge-Reihenfolge)
///  * Feste Feldreihenfolge, keine null-Felder (Weglassen statt "null")
///  * Messwerte invariant formatiert: keine Tausendertrenner, Punkt als
///    Dezimaltrenner, keine überflüssigen Nullen (1.50 ⇒ "1.5", 2.0 ⇒ "2")
///  * Strings JSON-escaped, UTF-8-Bytes gehasht, Hash als lowercase-Hex
/// Das JSON wird NUR gehasht, nie gespeichert/geparst — daher reicht ein
/// kontrollierter Eigenbau ohne System.Text.Json-Konfigurationsrisiken.
/// </summary>
public static class ProtocolHash
{
    public enum ItemResult { Ok, Defect, NotApplicable }

    public sealed record ProtocolItemContent(
        int Position,
        string Label,
        ItemResult Result,
        decimal? MeasuredValue,
        string? Unit,
        string? Note);

    public static string ComputeContentHash(IEnumerable<ProtocolItemContent> items)
    {
        var canonical = BuildCanonicalJson(items);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static string BuildCanonicalJson(IEnumerable<ProtocolItemContent> items)
    {
        var sb = new StringBuilder("{\"items\":[");
        bool firstItem = true;
        foreach (var i in items.OrderBy(i => i.Position))
        {
            if (!firstItem) sb.Append(',');
            firstItem = false;
            sb.Append("{\"position\":").Append(i.Position.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"label\":").Append(JsonString(i.Label));
            sb.Append(",\"result\":").Append(JsonString(ResultCode(i.Result)));
            if (i.MeasuredValue is { } v)
                sb.Append(",\"value\":").Append(CanonicalDecimal(v));
            if (!string.IsNullOrEmpty(i.Unit))
                sb.Append(",\"unit\":").Append(JsonString(i.Unit));
            if (!string.IsNullOrEmpty(i.Note))
                sb.Append(",\"note\":").Append(JsonString(i.Note));
            sb.Append('}');
        }
        sb.Append("]}");
        return sb.ToString();
    }

    private static string ResultCode(ItemResult r) => r switch
    {
        ItemResult.Ok => "ok",
        ItemResult.Defect => "defect",
        ItemResult.NotApplicable => "na",
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    /// <summary>1.50m ⇒ "1.5", 2.0m ⇒ "2", 0.1m ⇒ "0.1" — trailing zeros weg.</summary>
    internal static string CanonicalDecimal(decimal v)
    {
        // decimal trägt Skala mit (1.50m != "1.5" bei ToString) — Normalisierung:
        var normalized = v / 1.000000000000000000000000000000000m;
        return normalized.ToString(CultureInfo.InvariantCulture);
    }

    private static string JsonString(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);   // Nicht-ASCII bleibt roh (UTF-8-Bytes werden gehasht)
                    break;
            }
        }
        return sb.Append('"').ToString();
    }
}

/// <summary>
/// AP 7.2 Stolperfalle "Komma vs. Punkt": deutsche Tastatur liefert "1,5",
/// englisches Layout "1.5" — beides akzeptieren, Mehrdeutiges ablehnen.
/// </summary>
public static class MeasurementParser
{
    public static bool TryParse(string? input, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input.Trim().Replace(" ", "");

        int commas = s.Count(c => c == ',');
        int dots = s.Count(c => c == '.');
        // Mehrdeutig (Tausendertrenner-Verdacht wie "1.234,5" oder "1,2,3") ⇒ ablehnen —
        // im Wartungskontext sind Messwerte klein; lieber Rückfrage als stille Fehldeutung.
        if (commas + dots > 1) return false;

        s = s.Replace(',', '.');
        return decimal.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                                CultureInfo.InvariantCulture, out value);
    }
}
