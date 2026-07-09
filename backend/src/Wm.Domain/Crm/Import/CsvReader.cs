using System.Text;

namespace Wm.Domain.Crm.Import;

/// <summary>
/// AP 3.4 Schritt 1: robuster CSV-Parser für "Schmutz-Dateien" aus der Praxis.
/// Bewusst ohne externe Bibliothek — der Plan nennt CsvHelper, aber die hier
/// nötige Teilmenge (Quoting, Trennzeichen, Encoding) ist klein genug, um sie
/// kontrolliert selbst zu halten (Kernlogik = Geschäftsrisiko, selbst verstehen).
///
/// Behandelte Praxisfälle:
///  * UTF-8 mit/ohne BOM, UTF-16-BOM
///  * Windows-1252 (deutscher Excel-Standard!) per Heuristik: ist der Byte-Strom
///    kein gültiges striktes UTF-8, wird Windows-1252 angenommen
///  * Semikolon (deutsches Excel) vs. Komma — automatische Erkennung aus Kopfzeile
///  * RFC-4180-Quoting: "a;b", doppelte Anführungszeichen, Zeilenumbrüche im Feld
///  * CRLF/LF gemischt, leere Zeilen (werden übersprungen)
/// </summary>
public static class CsvReader
{
    /// <param name="OversizedRowNumbers">Excel-Zeilennummern mit NICHT-leerem Inhalt
    /// jenseits der Header-Breite — Datenverlust-Warnung statt stillem Verwerfen
    /// (Review-Befund: half zuvor auch, falsch erkannte Trennzeichen zu tarnen).</param>
    public sealed record CsvTable(char Delimiter, string[] Header, List<string[]> Rows,
        IReadOnlyList<int> OversizedRowNumbers);

    public static CsvTable Parse(byte[] fileBytes)
    {
        string text = DecodeText(fileBytes);
        char delimiter = DetectDelimiter(text);
        var records = ParseRecords(text, delimiter);
        if (records.Count == 0)
            throw new InvalidDataException("Die Datei enthält keine Datenzeilen.");

        var header = records[0].Select(h => h.Trim()).ToArray();
        var rows = new List<string[]>(records.Count - 1);
        var oversized = new List<int>();
        for (int r = 1; r < records.Count; r++)
        {
            var rec = records[r];
            if (rec.All(string.IsNullOrWhiteSpace)) continue;   // leere Zeilen
            // Zeilen auf Header-Breite normalisieren (zu kurz → auffüllen)
            var row = new string[header.Length];
            for (int i = 0; i < header.Length; i++)
                row[i] = i < rec.Length ? rec[i].Trim() : string.Empty;
            if (rec.Skip(header.Length).Any(c => !string.IsNullOrWhiteSpace(c)))
                oversized.Add(rows.Count + 2);   // Excel-Zählung nach Filterung leerer Zeilen
            rows.Add(row);
        }
        return new CsvTable(delimiter, header, rows, oversized);
    }

    // ---------------- Encoding ----------------

    internal static string DecodeText(byte[] bytes)
    {
        // BOMs zuerst
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        // Striktes UTF-8 versuchen; bei ungültigen Sequenzen → Windows-1252
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false,
                                          throwOnInvalidBytes: true);
        try { return strictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return DecodeWindows1252(bytes); }
    }

    /// <summary>
    /// Windows-1252 = ISO-8859-1, außer 0x80–0x9F (dort u. a. €, „ “ – — ").
    /// Eigene Tabelle statt NuGet-Paket System.Text.Encoding.CodePages.
    /// </summary>
    internal static string DecodeWindows1252(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length);
        foreach (byte b in bytes)
            sb.Append(b is >= 0x80 and <= 0x9F ? Cp1252High[b - 0x80] : (char)b);
        return sb.ToString();
    }

    private static readonly char[] Cp1252High =
    {
        '\u20AC','\u0081','\u201A','\u0192','\u201E','\u2026','\u2020','\u2021',
        '\u02C6','\u2030','\u0160','\u2039','\u0152','\u008D','\u017D','\u008F',
        '\u0090','\u2018','\u2019','\u201C','\u201D','\u2022','\u2013','\u2014',
        '\u02DC','\u2122','\u0161','\u203A','\u0153','\u009D','\u017E','\u0178',
    };

    // ---------------- Trennzeichen ----------------

    internal static char DetectDelimiter(string text)
    {
        // Erste nicht-leere Zeile zählt: Semikolons vs. Kommas AUSSERHALB von Quotes
        var firstLine = text.Split('\n').FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        int semi = 0, comma = 0; bool inQuotes = false;
        foreach (char c in firstLine)
        {
            if (c == '"') inQuotes = !inQuotes;
            else if (!inQuotes && c == ';') semi++;
            else if (!inQuotes && c == ',') comma++;
        }
        return semi >= comma ? ';' : ',';   // Gleichstand → Semikolon (deutscher Kontext)
    }

    // ---------------- RFC-4180-Zerlegung ----------------

    private static List<string[]> ParseRecords(string text, char delimiter)
    {
        var records = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);   // inkl. Zeilenumbrüche im Feld
            }
            else if (c == '"') inQuotes = true;
            else if (c == delimiter) { fields.Add(field.ToString()); field.Clear(); }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                fields.Add(field.ToString()); field.Clear();
                records.Add(fields.ToArray()); fields.Clear();
            }
            else field.Append(c);
        }
        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            records.Add(fields.ToArray());
        }
        return records;
    }
}
