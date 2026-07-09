using System.Text;
using Wm.Domain.Crm;

namespace Wm.Domain.Crm.Export;

/// <summary>
/// AP 10.1: CSV-Export. Eigenschaften (jede getestet):
///  * UTF-8 mit BOM — sonst zeigt deutsches Excel Umlaute kaputt (Plan-Anforderung)
///  * Semikolon + CRLF — deutsches Excel öffnet die Datei dann per Doppelklick korrekt
///  * RFC-4180-Quoting — symmetrisch zum eigenen CsvReader (Roundtrip-getestet)
///  * FORMEL-INJECTION-HÄRTUNG: Zellen, die mit = + - @ oder Tab/CR beginnen,
///    werden mit führendem Apostroph entschärft. Ein Kundenname "=WEBDIENST(...)"
///    würde sonst beim Öffnen in Excel AUSGEFÜHRT (klassischer CSV-Injection-Angriff
///    über nutzerkontrollierte Daten). Trade-off: der Apostroph ist im Reimport
///    sichtbar — bewusst akzeptiert, Sicherheit vor Roundtrip-Reinheit (ADR-Notiz).
///  * STREAMING: Rows werden lazy konsumiert (yield) — ein 500.000-Zeilen-Export
///    hält nie mehr als eine Zeile im Speicher (AP 10.1: Streaming-Response).
/// </summary>
public static class CsvExport
{
    public const char Bom = '\uFEFF';
    private const char Delimiter = ';';

    /// <summary>Liefert je Datensatz eine fertige CSV-Zeile inkl. CRLF; Zeile 1 trägt das BOM.</summary>
    public static IEnumerable<string> Render(string[] header, IEnumerable<string?[]> rows)
    {
        if (header.Length == 0) throw new ArgumentException("Header darf nicht leer sein.");
        yield return Bom + Record(header!);
        foreach (var row in rows)
        {
            if (row.Length != header.Length)
                throw new InvalidOperationException(
                    $"Zeile hat {row.Length} Spalten, Header {header.Length} — Export abgebrochen.");
            yield return Record(row);
        }
    }

    private static string Record(string?[] cells)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < cells.Length; i++)
        {
            if (i > 0) sb.Append(Delimiter);
            sb.Append(Encode(SanitizeAgainstFormulaInjection(cells[i] ?? string.Empty)));
        }
        return sb.Append("\r\n").ToString();
    }

    internal static string SanitizeAgainstFormulaInjection(string cell)
        => cell.Length > 0 && cell[0] is '=' or '+' or '-' or '@' or '\t' or '\r'
            ? "'" + cell
            : cell;

    internal static string Encode(string cell)
        => cell.Contains(Delimiter) || cell.Contains('"') || cell.Contains('\n') || cell.Contains('\r')
            ? "\"" + cell.Replace("\"", "\"\"") + "\""
            : cell;
}

/// <summary>Konkreter Kunden-Export (AP 10.1: "CSV-Export je Kerntabelle").</summary>
public static class CustomerCsvExport
{
    public static readonly string[] Header =
        ["Name", "E-Mail", "Telefon", "Straße", "PLZ", "Ort", "E-Mail-Einwilligung", "Notizen"];

    public static IEnumerable<string> Render(IEnumerable<Customer> customers)
        => CsvExport.Render(Header, customers
            .Where(c => c.DeletedAt is null)   // Soft-Gelöschte NIE exportieren
            .Select(c => new string?[]
            {
                c.DisplayName, c.Email, c.Phone, c.Street, c.PostalCode, c.City,
                c.EmailConsent ? "ja" : "nein", c.Notes,
            }));
}
