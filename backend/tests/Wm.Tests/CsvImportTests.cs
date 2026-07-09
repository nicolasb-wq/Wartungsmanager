using System.Text;
using Wm.Domain.Crm.Import;

namespace Wm.Tests;

public static class CsvImportTests
{
    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        // ---------------- Encoding ----------------
        ("UTF-8 mit BOM: BOM landet nicht im ersten Header", () =>
        {
            var bytes = new byte[] { 0xEF, 0xBB, 0xBF }
                .Concat(Utf8("Name;PLZ\nMüller;20095\n")).ToArray();
            var t = CsvReader.Parse(bytes);
            Assert.Equal("Name", t.Header[0]);
            Assert.Equal("Müller", t.Rows[0][0]);
        }),

        ("Windows-1252: Umlaute/ß/€ aus deutschen Excel-Bytes korrekt dekodiert", () =>
        {
            // "Name;Notiz\nMüßig;Preis 5€" — von Hand als CP1252-Bytes gebaut:
            // ü=0xFC ß=0xDF €=0x80 (0x80 ist in UTF-8 ungültig → Heuristik greift)
            var bytes = new List<byte>();
            bytes.AddRange(Utf8("Name;Notiz\nM"));
            bytes.Add(0xFC); bytes.Add(0xDF);
            bytes.AddRange(Utf8("ig;Preis 5"));
            bytes.Add(0x80);
            var t = CsvReader.Parse(bytes.ToArray());
            Assert.Equal("Müßig", t.Rows[0][0]);
            Assert.Equal("Preis 5€", t.Rows[0][1]);
        }),

        ("Reines ASCII bleibt unverändert (UTF-8-Pfad)", () =>
        {
            var t = CsvReader.Parse(Utf8("Name,Ort\nSmith,Berlin\n"));
            Assert.Equal("Smith", t.Rows[0][0]);
        }),

        // ---------------- Trennzeichen & Quoting ----------------
        ("Semikolon (deutsches Excel) wird erkannt", () =>
        {
            var t = CsvReader.Parse(Utf8("Name;PLZ;Ort\nA;1;B\n"));
            Assert.Equal(';', t.Delimiter);
            Assert.Equal(3, t.Header.Length);
        }),

        ("Komma wird erkannt, Semikolon in Quotes zählt nicht", () =>
        {
            var t = CsvReader.Parse(Utf8("Name,Notiz\nA,\"hallo; welt\"\n"));
            Assert.Equal(',', t.Delimiter);
            Assert.Equal("hallo; welt", t.Rows[0][1]);
        }),

        ("Quoting: doppelte Anführungszeichen und Zeilenumbruch im Feld", () =>
        {
            var t = CsvReader.Parse(Utf8("Name;Notiz\nA;\"Zeile1\nZeile2 \"\"zitiert\"\"\"\n"));
            Assert.Single(t.Rows);
            Assert.Equal("Zeile1\nZeile2 \"zitiert\"", t.Rows[0][1]);
        }),

        ("Leere Zeilen und CRLF werden verkraftet, zu kurze Zeilen aufgefüllt", () =>
        {
            var t = CsvReader.Parse(Utf8("Name;PLZ;Ort\r\nA;20095;Hamburg\r\n\r\nB;80331\r\n"));
            Assert.Equal(2, t.Rows.Count);
            Assert.Equal("", t.Rows[1][2]);   // fehlende Ort-Spalte → leer
        }),

        ("Review-Befund: überzählige gefüllte Spalten ⇒ Warnung statt stillem Datenverlust", () =>
        {
            var t = CsvReader.Parse(Utf8("Name;PLZ\nA;20095;EXTRA\nB;80331\n"));
            Assert.Single(t.OversizedRowNumbers);
            Assert.Equal(2, t.OversizedRowNumbers[0]);
            var r = CustomerImport.Validate(t,
                [CustomerImport.Field.DisplayName, CustomerImport.Field.PostalCode]);
            Assert.True(r.Warnings.Any(w => w.Message.Contains("Trennzeichen")),
                "Warnung muss auf mögliches Trennzeichen-Problem hinweisen");
            Assert.Equal(2, r.Valid.Count);   // Import läuft trotzdem weiter
        }),

        ("Überzählige LEERE Zellen (Excel-Artefakt ;;;) lösen KEINE Warnung aus", () =>
        {
            var t = CsvReader.Parse(Utf8("Name;PLZ\nA;20095;;\n"));
            Assert.Empty(t.OversizedRowNumbers);
        }),

        // ---------------- Mapping-Vorschlag ----------------
        ("Mapping: übliche deutsche Header werden erkannt", () =>
        {
            var m = CustomerImport.SuggestMapping(
                ["Kundenname", "E-Mail-Adresse", "Straße", "PLZ", "Ort", "Bemerkungen", "Kundennr"]);
            Assert.Equal(CustomerImport.Field.DisplayName, m[0]);
            Assert.Equal(CustomerImport.Field.Email, m[1]);
            Assert.Equal(CustomerImport.Field.Street, m[2]);
            Assert.Equal(CustomerImport.Field.PostalCode, m[3]);
            Assert.Equal(CustomerImport.Field.City, m[4]);
            Assert.Equal(CustomerImport.Field.Notes, m[5]);
            Assert.Equal(CustomerImport.Field.Ignore, m[6]);   // unbekannt → ignorieren
        }),

        ("Mapping: jede Zielspalte wird höchstens einmal vorgeschlagen", () =>
        {
            var m = CustomerImport.SuggestMapping(["Name", "Firma"]);
            Assert.Equal(CustomerImport.Field.DisplayName, m[0]);
            Assert.Equal(CustomerImport.Field.Ignore, m[1]);
        }),

        // ---------------- Validierungsbericht ----------------
        ("Validierung: fehlender Name ⇒ Fehler für DIESE Zeile, Rest importiert (kein Abbruch)", () =>
        {
            var t = CsvReader.Parse(Utf8("Name;PLZ\nA;20095\n;80331\nC;10115\n"));
            var r = CustomerImport.Validate(t,
                [CustomerImport.Field.DisplayName, CustomerImport.Field.PostalCode]);
            Assert.Equal(2, r.Valid.Count);
            Assert.Single(r.Errors);
            Assert.Equal(3, r.Errors[0].RowNumber);   // Excel-Zählung: Kopf=1, Zeile 3
        }),

        ("Validierung: kaputte E-Mail ⇒ Warnung, Kunde kommt OHNE E-Mail rein", () =>
        {
            var t = CsvReader.Parse(Utf8("Name;Email\nA;keinemail\nB;b@firma.de\n"));
            var r = CustomerImport.Validate(t,
                [CustomerImport.Field.DisplayName, CustomerImport.Field.Email]);
            Assert.Equal(2, r.Valid.Count);
            Assert.Single(r.Warnings);
            Assert.True(r.Valid[0].Email is null, "ungültige E-Mail muss verworfen werden");
            Assert.Equal("b@firma.de", r.Valid[1].Email);
        }),

        ("Validierung: 4-stellige PLZ ⇒ Warnung, wird aber übernommen", () =>
        {
            var t = CsvReader.Parse(Utf8("Name;PLZ\nA;1234\n"));
            var r = CustomerImport.Validate(t,
                [CustomerImport.Field.DisplayName, CustomerImport.Field.PostalCode]);
            Assert.Single(r.Warnings);
            Assert.Equal("1234", r.Valid[0].PostalCode);
        }),

        ("Validierung: ohne zugeordnetes Namensfeld wird abgewiesen", () =>
        {
            var t = CsvReader.Parse(Utf8("A;B\n1;2\n"));
            Assert.Throws<ArgumentException>(() => CustomerImport.Validate(t,
                [CustomerImport.Field.Ignore, CustomerImport.Field.Ignore]));
        }),

        // ---------------- Duplikate ----------------
        ("Duplikat: Name+PLZ-Match ist case-insensitiv", () =>
        {
            var c = new CustomerImport.ParsedCustomer(2, "Müller GmbH", null, null, null, "20095", null, null);
            Assert.True(CustomerImport.FindDuplicate(c, [("MÜLLER GMBH", "20095")]));
            Assert.False(CustomerImport.FindDuplicate(c, [("Müller GmbH", "80331")]));
            Assert.False(CustomerImport.FindDuplicate(c, [("Andere", "20095")]));
        }),

        // ---------------- Performance (AP 3.4 Schritt 5: 5.000 Zeilen) ----------------
        ("Performance: 5.000 Zeilen parsen+validieren in < 2 s", () =>
        {
            var sb = new StringBuilder("Name;Email;PLZ;Ort\n");
            for (int i = 0; i < 5000; i++)
                sb.Append($"Kunde {i};k{i}@test.de;20095;Hamburg\n");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var t = CsvReader.Parse(Utf8(sb.ToString()));
            var r = CustomerImport.Validate(t,
                [CustomerImport.Field.DisplayName, CustomerImport.Field.Email,
                 CustomerImport.Field.PostalCode, CustomerImport.Field.City]);
            sw.Stop();
            Assert.Equal(5000, r.Valid.Count);
            Assert.True(sw.ElapsedMilliseconds < 2000, $"zu langsam: {sw.ElapsedMilliseconds} ms");
        }),
    };
}
