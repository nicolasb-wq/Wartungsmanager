namespace Wm.Domain.Crm.Import;

/// <summary>
/// AP 3.4 Schritte 1(2)–(3) + 2: der fachliche Kern des zweistufigen Imports.
///  * <see cref="SuggestMapping"/>: System rät Spaltenzuordnung per Header-Namen vor
///  * <see cref="Validate"/>: Validierungsbericht je Zeile — Zeilenfehler brechen
///    NIE den Gesamtimport ab (Fehlerliste wird gesammelt, Stolperfallen-Regel)
///  * <see cref="FindDuplicate"/>: Match auf Name+PLZ (Option überspringen/anlegen
///    trifft der Nutzer in der UI)
/// Pure Funktionen — CsvEndpoints (POST /customers/import) hängt DB-Zugriff + Transaktion dran.
/// </summary>
public static class CustomerImport
{
    public enum Field { Ignore, DisplayName, Email, Phone, Street, PostalCode, City, Notes }

    /// <summary>Header-Synonyme aus der Praxis (Lexware/Excel/Handwerkersoftware-Exporte).</summary>
    private static readonly (Field Field, string[] Aliases)[] HeaderAliases =
    [
        (Field.DisplayName, ["name", "kunde", "kundenname", "nachname", "firma", "bezeichnung"]),
        (Field.Email,       ["email", "e-mail", "mail", "emailadresse", "e-mail-adresse"]),
        (Field.Phone,       ["telefon", "tel", "telefonnummer", "phone", "mobil", "handy"]),
        (Field.Street,      ["strasse", "straße", "str", "adresse", "anschrift"]),
        (Field.PostalCode,  ["plz", "postleitzahl", "zip"]),
        (Field.City,        ["ort", "stadt", "city", "wohnort"]),
        (Field.Notes,       ["notiz", "notizen", "bemerkung", "bemerkungen", "anmerkung"]),
    ];

    public static Field[] SuggestMapping(string[] header)
    {
        var result = new Field[header.Length];
        var used = new HashSet<Field>();
        for (int i = 0; i < header.Length; i++)
        {
            var norm = header[i].Trim().ToLowerInvariant()
                .Replace("-", "").Replace("_", "").Replace(" ", "");
            foreach (var (field, aliases) in HeaderAliases)
            {
                if (!used.Contains(field) && aliases.Any(a =>
                        norm == a.Replace("-", "") || norm.StartsWith(a.Replace("-", ""))))
                {
                    result[i] = field;
                    used.Add(field);   // jede Zielspalte höchstens einmal vorschlagen
                    break;
                }
            }
        }
        return result;
    }

    public sealed record RowIssue(int RowNumber, string Column, string Message);

    public sealed record ParsedCustomer(
        int RowNumber, string DisplayName, string? Email, string? Phone,
        string? Street, string? PostalCode, string? City, string? Notes);

    public sealed record ValidationReport(
        List<ParsedCustomer> Valid, List<RowIssue> Errors, List<RowIssue> Warnings);

    public static ValidationReport Validate(CsvReader.CsvTable table, Field[] mapping)
    {
        if (mapping.Length != table.Header.Length)
            throw new ArgumentException("Mapping muss so viele Einträge wie Spalten haben.");
        if (!mapping.Contains(Field.DisplayName))
            throw new ArgumentException("Ein Name/Kunde-Feld muss zugeordnet sein.");

        var report = new ValidationReport([], [], []);
        foreach (var rowNo in table.OversizedRowNumbers)
            report.Warnings.Add(new RowIssue(rowNo, "Zeile",
                "Zeile hat mehr gefüllte Spalten als die Kopfzeile — überzählige Werte werden ignoriert. Trennzeichen prüfen!"));
        for (int r = 0; r < table.Rows.Count; r++)
        {
            int rowNumber = r + 2;   // 1-basiert + Kopfzeile → wie in Excel sichtbar
            string? Get(Field f)
            {
                int idx = Array.IndexOf(mapping, f);
                if (idx < 0) return null;
                var v = table.Rows[r][idx];
                return string.IsNullOrWhiteSpace(v) ? null : v;
            }

            var name = Get(Field.DisplayName);
            if (name is null)
            {
                report.Errors.Add(new RowIssue(rowNumber, "Name", "Name fehlt — Zeile wird übersprungen."));
                continue;   // Fehler sammeln, NICHT abbrechen
            }

            var email = Get(Field.Email);
            if (email is not null && !LooksLikeEmail(email))
            {
                report.Warnings.Add(new RowIssue(rowNumber, "E-Mail",
                    $"'{email}' sieht nicht wie eine E-Mail-Adresse aus — wird ohne E-Mail importiert."));
                email = null;
            }

            var plz = Get(Field.PostalCode);
            if (plz is not null && !(plz.Length == 5 && plz.All(char.IsDigit)))
                report.Warnings.Add(new RowIssue(rowNumber, "PLZ",
                    $"'{plz}' ist keine 5-stellige PLZ — wird trotzdem übernommen."));

            report.Valid.Add(new ParsedCustomer(rowNumber, name, email, Get(Field.Phone),
                Get(Field.Street), plz, Get(Field.City), Get(Field.Notes)));
        }
        return report;
    }

    /// <summary>Duplikat-Strategie AP 3.4 Schritt 2: Match auf Name+PLZ (case-insensitiv).</summary>
    public static bool FindDuplicate(
        ParsedCustomer candidate, IEnumerable<(string DisplayName, string? PostalCode)> existing)
        => existing.Any(e =>
            string.Equals(e.DisplayName?.Trim(), candidate.DisplayName.Trim(),
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(e.PostalCode?.Trim() ?? "", candidate.PostalCode?.Trim() ?? "",
                StringComparison.Ordinal));

    /// <summary>Bewusst grob: Import soll tolerant sein, harte Prüfung macht der Mailversand.</summary>
    internal static bool LooksLikeEmail(string s)
    {
        int at = s.IndexOf('@');
        return at > 0 && at < s.Length - 3 && s.IndexOf('.', at) > at + 1 && !s.Contains(' ');
    }
}
