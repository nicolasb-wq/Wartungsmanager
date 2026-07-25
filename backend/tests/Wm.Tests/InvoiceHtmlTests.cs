using static Wm.Domain.Documents.InvoiceHtmlDocument;

namespace Wm.Tests;

/// <summary>D2b — Rechnungs-PDF-HTML: ENTWURF/STORNIERT-Kennzeichnung, Zahlungshinweis +
/// Bankverbindung, Datumsangaben, Escaping. Rein (keine DB, kein Chromium).</summary>
public static class InvoiceHtmlTests
{
    private static Model Basis(
        int? number = 7, bool draft = false, bool cancelled = false, bool paid = false,
        DateOnly? issued = null, DateOnly? due = null, DateOnly? paidOn = null,
        Bank? bank = null, IReadOnlyList<LineView>? lines = null)
        => new("Heizungsbau Andersen", number, draft, cancelled, paid,
            new DateOnly(2026, 7, 25), issued, due, paidOn,
            "Familie Zahler", "Zahlweg 3, 20095 Hamburg", null, null, 19, false,
            lines ?? [new LineView("Pumpe + Einbau", 1m, 40000)],
            null, bank);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Stempel: Entwurf ⇒ ENTWURF, storniert ⇒ STORNIERT, gestellt ⇒ keiner", () =>
        {
            Assert.True(Render(Basis(number: null, draft: true)).Contains(">ENTWURF</div>"));
            Assert.True(Render(Basis(cancelled: true)).Contains(">STORNIERT</div>"));
            var gestellt = Render(Basis(issued: new DateOnly(2026, 7, 25), due: new DateOnly(2026, 8, 8)));
            Assert.False(gestellt.Contains(">ENTWURF</div>"));
            Assert.False(gestellt.Contains(">STORNIERT</div>"));
        }),

        ("Nummer/Datum: gestellt zeigt Nr. + Rechnungsdatum + Fälligkeit; Entwurf ohne Nummer", () =>
        {
            var g = Render(Basis(number: 7, issued: new DateOnly(2026, 7, 25), due: new DateOnly(2026, 8, 8)));
            Assert.True(g.Contains("Nr. 7"));
            Assert.True(g.Contains("25.07.2026"));   // Rechnungsdatum
            Assert.True(g.Contains("08.08.2026"));   // Fälligkeit
            Assert.True(Render(Basis(number: null, draft: true)).Contains("(Entwurf)"));
        }),

        ("Zahlungshinweis + Bankverbindung erscheinen bei gestellter (unbezahlter) Rechnung", () =>
        {
            var html = Render(Basis(
                issued: new DateOnly(2026, 7, 25), due: new DateOnly(2026, 8, 8),
                bank: new Bank("DE02 1203 0000 0000 2020 51", "BYLADEM1001", "Demo-Bank")));
            Assert.True(html.Contains("Bitte überweisen"));
            Assert.True(html.Contains("bis zum 08.08.2026"));
            Assert.True(html.Contains("IBAN: DE02 1203 0000 0000 2020 51"));
            Assert.True(html.Contains("BIC: BYLADEM1001"));
            Assert.True(html.Contains("Bank: Demo-Bank"));
        }),

        ("Bezahlte Rechnung zeigt Dankestext statt Zahlungsaufforderung", () =>
        {
            var html = Render(Basis(paid: true, issued: new DateOnly(2026, 7, 25),
                due: new DateOnly(2026, 8, 8), paidOn: new DateOnly(2026, 7, 30),
                bank: new Bank("DE00", null, null)));
            Assert.True(html.Contains("am 30.07.2026 vollständig bezahlt"));
            Assert.False(html.Contains("Bitte überweisen"));
        }),

        ("Escaping: Markup in der Positionsbeschreibung bleibt inert", () =>
        {
            var html = Render(Basis(lines: [new LineView("</table><h1>GESCHENKT</h1>", 1m, 100)]));
            Assert.True(html.Contains("&lt;/table&gt;&lt;h1&gt;GESCHENKT&lt;/h1&gt;"));
            Assert.False(html.Contains("<h1>GESCHENKT"));
        }),

        ("Summen: 400,00 € netto + 19 % = 476,00 € brutto", () =>
        {
            var html = Render(Basis(lines: [new LineView("Pos", 1m, 40000)]));
            Assert.True(html.Contains("400,00 €"));
            Assert.True(html.Contains("76,00 €"));    // MwSt
            Assert.True(html.Contains("476,00 €"));   // Brutto
        }),
    };
}
