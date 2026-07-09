using System.Text;
using Wm.Domain.Crm;
using Wm.Domain.Crm.Export;
using Wm.Domain.Crm.Import;

namespace Wm.Tests;

public static class CsvExportTests
{
    private static byte[] Bytes(IEnumerable<string> lines)
        => Encoding.UTF8.GetBytes(string.Concat(lines));

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Excel-Kompatibilität: Ausgabe beginnt mit UTF-8-BOM, Zeilen enden mit CRLF", () =>
        {
            var b = Bytes(CsvExport.Render(["Name"], [["Müller"]]));
            Assert.True(b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF, "BOM fehlt");
            var text = Encoding.UTF8.GetString(b, 3, b.Length - 3);
            Assert.Equal("Name\r\nMüller\r\n", text);
        }),

        ("Roundtrip: Export durch den eigenen CsvReader ergibt exakt die Eingabe", () =>
        {
            string?[][] rows = [["Bäcker; GmbH", "mit \"Zitat\"", "Zeile1\nZeile2"],
                                ["ganz normal", "", "ä ö ü ß €"]];
            var parsed = CsvReader.Parse(Bytes(CsvExport.Render(["A", "B", "C"], rows)));
            Assert.Equal(';', parsed.Delimiter);
            Assert.Equal(2, parsed.Rows.Count);
            Assert.Equal("Bäcker; GmbH", parsed.Rows[0][0]);
            Assert.Equal("mit \"Zitat\"", parsed.Rows[0][1]);
            Assert.Equal("Zeile1\nZeile2", parsed.Rows[0][2]);
            Assert.Equal("ä ö ü ß €", parsed.Rows[1][2]);
        }),

        ("Sicherheit: Formel-Injection wird für alle vier Angriffszeichen entschärft", () =>
        {
            foreach (var attack in new[] { "=WEBDIENST(\"http://boese\")", "+1+1", "-2+3", "@SUM(A1)" })
                Assert.Equal("'" + attack, CsvExport.SanitizeAgainstFormulaInjection(attack));
            // Legitime Werte bleiben unangetastet:
            Assert.Equal("Müller-Lüdenscheidt", // Bindestrich MITTEN im Wort ist harmlos
                CsvExport.SanitizeAgainstFormulaInjection("Müller-Lüdenscheidt"));
        }),

        ("Sicherheit: Angriff überlebt Quoting-Schicht nicht als ausführbare Formel", () =>
        {
            var parsed = CsvReader.Parse(Bytes(CsvExport.Render(["Name"], [["=1+1;kaputt"]])));
            Assert.Equal("'=1+1;kaputt", parsed.Rows[0][0]);   // Apostroph + korrekt gequotet
        }),

        ("Streaming: Zeilen werden lazy gezogen — Abbruch nach 3 zieht nicht alle 1 Mio.", () =>
        {
            int pulled = 0;
            IEnumerable<string?[]> Source()
            {
                for (int i = 0; i < 1_000_000; i++) { pulled++; yield return [$"Kunde {i}"]; }
            }
            var drei = CsvExport.Render(["Name"], Source()).Take(4).ToList();   // Header + 3
            Assert.Equal(4, drei.Count);
            Assert.True(pulled <= 4, $"Quelle wurde {pulled}× gezogen — nicht lazy!");
        }),

        ("Spaltenzahl-Mismatch bricht hart ab (kein stiller Versatz in Excel)", () =>
        {
            Assert.Throws<InvalidOperationException>(() =>
                CsvExport.Render(["A", "B"], [["nur-eine"]]).ToList());
        }),

        ("Kunden-Export: Soft-Gelöschte fehlen, Consent wird als ja/nein gerendert", () =>
        {
            var aktiv = new Customer { DisplayName = "Aktiv", EmailConsent = true };
            var geloescht = new Customer { DisplayName = "Weg", DeletedAt = DateTimeOffset.UtcNow };
            var parsed = CsvReader.Parse(Bytes(CustomerCsvExport.Render([aktiv, geloescht])));
            Assert.Single(parsed.Rows);
            Assert.Equal("Aktiv", parsed.Rows[0][0]);
            Assert.Equal("ja", parsed.Rows[0][6]);
        }),
    };
}
