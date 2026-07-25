using System.Text;
using Wm.Domain.Crm.Import;
using Wm.Domain.Sales.Export;

namespace Wm.Tests;

/// <summary>Buchhaltungs-Export der Rechnungen: deutsches Geld-/Datumsformat, Statusbenennung,
/// und dass die gehärtete CSV-Mechanik (BOM/CRLF/Quoting) durchschlägt.</summary>
public static class InvoiceCsvExportTests
{
    private static byte[] Bytes(IEnumerable<string> lines)
        => Encoding.UTF8.GetBytes(string.Concat(lines));

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Euro: Cent → deutsches Komma-Format mit zwei Nachkommastellen", () =>
        {
            Assert.Equal("0,00", InvoiceCsvExport.Euro(0));
            Assert.Equal("0,05", InvoiceCsvExport.Euro(5));
            Assert.Equal("476,00", InvoiceCsvExport.Euro(47600));
            Assert.Equal("1234,56", InvoiceCsvExport.Euro(123456));
        }),

        ("Zeile: Nummer, Datum (tt.MM.jjjj), Beträge und Status werden korrekt geschrieben", () =>
        {
            var row = new InvoiceExportRow(
                Number: 7,
                IssuedOn: new DateOnly(2026, 3, 5), DueOn: new DateOnly(2026, 3, 19),
                CustomerName: "Familie Zahler",
                NetCents: 40000, TaxCents: 7600, GrossCents: 47600, ReminderFeeCents: 500,
                PaidCents: 20000, OpenCents: 28100, PaidOn: null, Status: "issued");

            var parsed = CsvReader.Parse(Bytes(InvoiceCsvExport.Render([row])));
            Assert.Equal(12, parsed.Header.Length);
            Assert.True(parsed.Header[0].EndsWith("Rechnungsnr."), "erste Spalte = Rechnungsnr.");   // BOM tolerant
            Assert.Equal("Status", parsed.Header[11]);
            var r = parsed.Rows[0];
            Assert.Equal("7", r[0]);
            Assert.Equal("05.03.2026", r[1]);
            Assert.Equal("19.03.2026", r[2]);
            Assert.Equal("Familie Zahler", r[3]);
            Assert.Equal("400,00", r[4]);   // Netto
            Assert.Equal("476,00", r[6]);   // Brutto
            Assert.Equal("5,00", r[7]);     // Mahngebühr
            Assert.Equal("200,00", r[8]);   // Bezahlt
            Assert.Equal("281,00", r[9]);   // Offen
            Assert.Equal("", r[10]);        // Bezahlt am (leer)
            Assert.Equal("Gestellt", r[11]);
        }),

        ("Status: englische Codes werden auf deutsche Labels abgebildet", () =>
        {
            InvoiceExportRow Row(string s) => new(1, new DateOnly(2026, 1, 1), null, "K",
                0, 0, 0, 0, 0, 0, null, s);
            string Status(string s) => CsvReader.Parse(Bytes(InvoiceCsvExport.Render([Row(s)]))).Rows[0][11];
            Assert.Equal("Gestellt", Status("issued"));
            Assert.Equal("Bezahlt", Status("paid"));
            Assert.Equal("Storniert", Status("cancelled"));
        }),
    };
}
