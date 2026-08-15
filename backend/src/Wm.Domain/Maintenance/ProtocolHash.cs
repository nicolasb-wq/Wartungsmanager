using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Wm.Domain.Maintenance;

/// <summary>
/// AP 7.3 Schritt 3: Revisionsnachweis — SHA-256 über ein KANONISCHES JSON des
/// Protokollinhalts. Kanonisch heißt: gleicher Inhalt ⇒ byte-identisches JSON,
/// unabhängig davon, in welcher Reihenfolge oder Locale die Daten ankamen.
/// Regeln (jede einzeln getestet):
///  * Items sortiert nach Position, Fotos nach Id (nicht Einfüge-Reihenfolge)
///  * Feste Feldreihenfolge, keine null-Felder (Weglassen statt "null")
///  * Messwerte invariant formatiert: keine Tausendertrenner, Punkt als
///    Dezimaltrenner, keine überflüssigen Nullen (1.50 ⇒ "1.5", 2.0 ⇒ "2")
///  * Strings JSON-escaped, UTF-8-Bytes gehasht, Hash als lowercase-Hex
/// Das JSON wird NUR gehasht, nie gespeichert/geparst — daher reicht ein
/// kontrollierter Eigenbau ohne System.Text.Json-Konfigurationsrisiken.
///
/// VERSIONIERT (Spalte protocol.content_hash_version, Migration 065). Ein
/// Revisionsnachweis, dessen Regeln sich ändern, entwertet rückwirkend jeden
/// Altbestand — deshalb wird die Regelfassung MITGESPEICHERT und v1 hier
/// byte-genau konserviert. Prüfen heißt: mit der Fassung nachrechnen, die am
/// Protokoll steht. <see cref="V1"/> darf NIE wieder angefasst werden.
///
/// v1 (bis Migration 064): nur Position, Label, Ergebnis, Messwert, Einheit,
/// Notiz — und ein leeres Ergebnis wurde als „ok" gehasht. Ein NIE geprüfter
/// Prüfpunkt war vom bewusst abgehakten nicht unterscheidbar; Mangeltext,
/// Mangelschwere, Prüfpunkt-Typ, Fotos und Unterschrift lagen ganz außerhalb
/// des Nachweises, obwohl der Freeze-Trigger sie mit einfriert.
/// v2 (ab 065): deckt ALLES ab, was der Abschluss versiegelt.
/// </summary>
public static class ProtocolHash
{
    /// <summary>Regelfassung, mit der NEUE Abschlüsse gehasht werden.</summary>
    public const int CurrentVersion = 2;
    public const int V1 = 1;
    public const int V2 = 2;

    public enum ItemResult { Ok, Defect, NotApplicable }

    /// <summary>
    /// Ein Prüfpunkt, kanonisiert. <see cref="Result"/> ist NULLABLE: „noch nicht
    /// beurteilt" ist ein eigener Zustand und wird ab v2 auch als eigener Code
    /// gehasht (v1 kollabierte ihn zu „ok" — siehe Klassenkommentar).
    /// </summary>
    public sealed record ProtocolItemContent(
        int Position,
        string Label,
        ItemResult? Result,
        decimal? MeasuredValue,
        string? Unit,
        string? Note,
        ChecklistItemType Type = ChecklistItemType.Check,
        string? DefectDescription = null,
        DefectSeverity? DefectSeverity = null,
        bool DefectRepairRecommended = false);

    /// <summary>
    /// Ein eingefrorenes Foto. <see cref="Sha256"/> ist der Hash der BILDBYTES —
    /// damit deckt der Nachweis nicht nur „welche Fotos hingen dran", sondern auch
    /// „mit welchem Inhalt". Der Adapter bildet ihn beim Lesen (die Bytes selbst
    /// gehören nicht in die Domäne).
    /// </summary>
    public sealed record ProtocolPhotoContent(
        Guid PhotoId,
        int? ItemPosition,
        string? PartLabel,
        string ContentType,
        string Sha256);

    /// <summary>
    /// Alles, was der Abschluss versiegelt. Items + Fotos liefert der Port aus der
    /// DB, die Unterschriftsfelder kommen aus dem Abschluss-Aufruf selbst (sie
    /// werden in DERSELBEN Transaktion geschrieben, stehen zur Hash-Zeit also noch
    /// nicht in der Tabelle).
    /// </summary>
    public sealed record ProtocolContent(
        IReadOnlyList<ProtocolItemContent> Items,
        IReadOnlyList<ProtocolPhotoContent> Photos,
        string? SignerName,
        bool CustomerAbsent,
        string? SignatureSha256);

    /// <summary>
    /// v1-Einstieg — NUR für Altbestand und den Demo-Renderer. Neue Abschlüsse
    /// gehen über <see cref="Compute"/> mit <see cref="CurrentVersion"/>.
    /// </summary>
    public static string ComputeContentHash(IEnumerable<ProtocolItemContent> items)
        => Sha256Hex(Encoding.UTF8.GetBytes(BuildCanonicalJson(items)));

    /// <summary>
    /// Rechnet den Hash in der ANGEGEBENEN Regelfassung. Beim Prüfen wird genau die
    /// Fassung übergeben, die am Protokoll gespeichert ist.
    /// </summary>
    public static string Compute(ProtocolContent content, int version) => version switch
    {
        V1 => ComputeContentHash(content.Items),
        V2 => Sha256Hex(Encoding.UTF8.GetBytes(BuildCanonicalJsonV2(content))),
        _ => throw new UnknownHashVersionException(version),
    };

    public static string Sha256Hex(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string Sha256HexOfText(string text)
        => Sha256Hex(Encoding.UTF8.GetBytes(text));

    /// <summary>
    /// v1-Kanonisierung. EINGEFROREN: jede Änderung hier entwertet den
    /// Revisionsnachweis aller vor Migration 065 abgeschlossenen Protokolle.
    /// Der null⇒"ok"-Kollaps ist deshalb ABSICHTLICH erhalten — er war die
    /// damalige Regel, und der Nachweis muss die damalige Regel nachrechnen.
    /// </summary>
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
            sb.Append(",\"result\":").Append(JsonString(ResultCodeV1(i.Result)));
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

    /// <summary>
    /// v2-Kanonisierung: deckt den GESAMTEN eingefrorenen Inhalt ab — Prüfpunkt-Typ,
    /// unbeurteilte Prüfpunkte als eigener Code, Mangel-Entwurf (Text/Schwere/
    /// Reparaturempfehlung), alle Fotos inklusive Bild-Prüfsumme sowie Unterzeichner,
    /// Abwesenheitsvermerk und Unterschriftsbild.
    /// Struktur ist selbstbeschreibend („v":2) — ein v1-JSON kann nie versehentlich
    /// als v2 gelesen werden und umgekehrt.
    /// </summary>
    internal static string BuildCanonicalJsonV2(ProtocolContent c)
    {
        var sb = new StringBuilder("{\"v\":2,\"protocol\":{");
        sb.Append("\"customerAbsent\":").Append(c.CustomerAbsent ? "true" : "false");
        if (!string.IsNullOrEmpty(c.SignerName))
            sb.Append(",\"signer\":").Append(JsonString(c.SignerName));
        if (!string.IsNullOrEmpty(c.SignatureSha256))
            sb.Append(",\"signature\":").Append(JsonString(c.SignatureSha256));
        sb.Append("},\"items\":[");

        bool first = true;
        foreach (var i in c.Items.OrderBy(i => i.Position))
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"position\":").Append(i.Position.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"label\":").Append(JsonString(i.Label));
            sb.Append(",\"type\":").Append(JsonString(TypeCode(i.Type)));
            sb.Append(",\"result\":").Append(JsonString(ResultCodeV2(i.Result)));
            if (i.MeasuredValue is { } v)
                sb.Append(",\"value\":").Append(CanonicalDecimal(v));
            if (!string.IsNullOrEmpty(i.Unit))
                sb.Append(",\"unit\":").Append(JsonString(i.Unit));
            if (!string.IsNullOrEmpty(i.Note))
                sb.Append(",\"note\":").Append(JsonString(i.Note));
            if (!string.IsNullOrEmpty(i.DefectDescription))
            {
                sb.Append(",\"defect\":{\"description\":").Append(JsonString(i.DefectDescription));
                sb.Append(",\"severity\":")
                  .Append(JsonString(SeverityCode(i.DefectSeverity ?? Maintenance.DefectSeverity.Medium)));
                sb.Append(",\"repairRecommended\":").Append(i.DefectRepairRecommended ? "true" : "false");
                sb.Append('}');
            }
            sb.Append('}');
        }

        sb.Append("],\"photos\":[");
        first = true;
        // Nach Id sortiert: die Aufnahmereihenfolge (created_at) ist kein stabiler
        // Schlüssel — zwei Fotos derselben Sekunde dürfen den Hash nicht würfeln.
        foreach (var p in c.Photos.OrderBy(p => p.PhotoId.ToString("D"), StringComparer.Ordinal))
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"id\":").Append(JsonString(p.PhotoId.ToString("D")));
            if (p.ItemPosition is { } pos)
                sb.Append(",\"item\":").Append(pos.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(p.PartLabel))
                sb.Append(",\"part\":").Append(JsonString(p.PartLabel));
            sb.Append(",\"type\":").Append(JsonString(p.ContentType));
            sb.Append(",\"sha256\":").Append(JsonString(p.Sha256));
            sb.Append('}');
        }
        sb.Append("]}");
        return sb.ToString();
    }

    /// <summary>v1-Regel: „nicht beurteilt" war von „ok" nicht zu unterscheiden.</summary>
    private static string ResultCodeV1(ItemResult? r) => r switch
    {
        ItemResult.Defect => "defect",
        ItemResult.NotApplicable => "na",
        _ => "ok",
    };

    /// <summary>v2-Regel: „nicht beurteilt" ist ein EIGENER Zustand.</summary>
    private static string ResultCodeV2(ItemResult? r) => r switch
    {
        null => "open",
        ItemResult.Ok => "ok",
        ItemResult.Defect => "defect",
        ItemResult.NotApplicable => "na",
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    private static string TypeCode(ChecklistItemType t) => t switch
    {
        ChecklistItemType.Check => "check",
        ChecklistItemType.Measurement => "measurement",
        ChecklistItemType.Note => "note",
        _ => throw new ArgumentOutOfRangeException(nameof(t)),
    };

    private static string SeverityCode(DefectSeverity s) => s switch
    {
        Maintenance.DefectSeverity.Low => "low",
        Maintenance.DefectSeverity.Medium => "medium",
        Maintenance.DefectSeverity.High => "high",
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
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
/// Am Protokoll steht eine Regelfassung, die dieser Stand nicht kennt (Downgrade nach
/// einem Deploy). Das ist ausdrücklich KEIN „Hash stimmt nicht" — es ist „kann hier
/// nicht geprüft werden"; die Prüfung meldet das getrennt, damit niemand ein gültiges
/// Protokoll für manipuliert hält.
/// </summary>
public sealed class UnknownHashVersionException(int version)
    : Exception($"Unbekannte Hash-Regelfassung {version} — dieser Programmstand kann den "
                + "Revisionsnachweis nicht nachrechnen.")
{
    public int Version { get; } = version;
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
