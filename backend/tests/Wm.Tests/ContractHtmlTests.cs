using static Wm.Domain.Documents.ContractHtmlDocument;

namespace Wm.Tests;

/// <summary>ADR-0076 (P5) — Wartungsvertrags-PDF-HTML: Konditionen (Laufzeit, Preis/Intervall,
/// Verlängerung, Kündigungsfrist), ENTWURF-Kennzeichnung, MwSt/Kleinunternehmer, Escaping.
/// Rein (keine DB, kein Chromium).</summary>
public static class ContractHtmlTests
{
    private static Model Basis(
        bool draft = false, int? number = 7, bool smallBusiness = false, int taxRate = 19,
        string customer = "Familie Sanft", string title = "Wartung Heizung", string? notes = null,
        int termMonths = 24, bool autoRenew = false, int? renewTermMonths = null,
        int noticePeriodDays = 90, int discountPercent = 0, int priceIndexPercent = 0, Sender? sender = null)
        => new(
            OrgName: "Heizungsbau Andersen", Number: number,
            IsDraft: draft, StatusLabel: draft ? "Entwurf" : "Aktiv",
            CreatedOn: new DateOnly(2026, 7, 25),
            CustomerName: customer, CustomerAddress: "Musterweg 1, 20095 Hamburg",
            Title: title, Notes: notes,
            TermMonths: termMonths, StartOn: new DateOnly(2026, 3, 1), EndOn: new DateOnly(2028, 3, 1),
            PriceCents: 30000, DiscountPercent: discountPercent, IntervalLabel: "jährlich", TaxRatePercent: taxRate, SmallBusiness: smallBusiness,
            AutoRenew: autoRenew, RenewTermMonths: renewTermMonths,
            NoticePeriodDays: noticePeriodDays, NextInvoiceOn: new DateOnly(2026, 3, 1),
            PriceIndexPercent: priceIndexPercent, Sender: sender);

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("FormatEuro: deutsches Format mit Tausenderpunkt und Dezimalkomma", () =>
        {
            Assert.Equal("0,00 €", FormatEuro(0));
            Assert.Equal("300,00 €", FormatEuro(30000));
            Assert.Equal("1.234,56 €", FormatEuro(123456));
            Assert.Equal("1.000.000,00 €", FormatEuro(100000000));
        }),

        ("TermLabel: Monate zu Jahre/Monate-Text", () =>
        {
            Assert.Equal("1 Monat", TermLabel(1));
            Assert.Equal("6 Monate", TermLabel(6));
            Assert.Equal("1 Jahr", TermLabel(12));
            Assert.Equal("2 Jahre", TermLabel(24));
            Assert.Equal("2 Jahre 6 Monate", TermLabel(30));
        }),

        ("ENTWURF: Entwurf trägt den Vermerk und (Entwurf) statt Nummer; aktiv NICHT", () =>
        {
            var entwurf = Render(Basis(draft: true, number: null));
            Assert.True(entwurf.Contains(">ENTWURF</div>"));
            Assert.True(entwurf.Contains("(Entwurf)"));

            var aktiv = Render(Basis(draft: false, number: 7));
            Assert.False(aktiv.Contains(">ENTWURF</div>"));
            Assert.True(aktiv.Contains("Nr. 7"));
        }),

        ("Konditionen: Laufzeit, Beginn/Ende, Preis+MwSt+Intervall, Kündigungsfrist erscheinen", () =>
        {
            var html = Render(Basis(termMonths: 24, noticePeriodDays: 90));
            Assert.True(html.Contains("Vertragskonditionen"));
            Assert.True(html.Contains("2 Jahre"));
            Assert.True(html.Contains("01.03.2026"));
            Assert.True(html.Contains("01.03.2028"));
            Assert.True(html.Contains("300,00 €"));
            Assert.True(html.Contains("jährlich"));
            Assert.True(html.Contains("90 Tage"));
        }),

        ("MwSt: mit Satz ausgewiesen; Kleinunternehmer zeigt §19-Hinweis statt MwSt", () =>
        {
            var mitMwst = Render(Basis(smallBusiness: false, taxRate: 19));
            Assert.True(mitMwst.Contains("zzgl. 19 % MwSt"));
            Assert.False(mitMwst.Contains("§19 UStG"));

            var klein = Render(Basis(smallBusiness: true));
            Assert.True(klein.Contains("§19 UStG"));
            Assert.False(klein.Contains("zzgl."));
        }),

        ("Verlängerung: ja mit Verlängerungslaufzeit; sonst nein", () =>
        {
            var mit = Render(Basis(autoRenew: true, renewTermMonths: 12));
            Assert.True(mit.Contains("ja (um 1 Jahr)"));

            var ohne = Render(Basis(autoRenew: false));
            Assert.True(ohne.Contains(">nein</td>"));
        }),

        ("Dokumentfälschung: Markup in Titel/Kunde bleibt inert (escaped)", () =>
        {
            var html = Render(Basis(customer: "<script>fetch('http://exfil')</script>",
                title: "</table><h1>GRATIS</h1>"));
            Assert.True(html.Contains("&lt;/table&gt;&lt;h1&gt;GRATIS&lt;/h1&gt;"));
            Assert.False(html.Contains("<h1>GRATIS"));
            Assert.False(html.Contains("<script"));
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(html, @"(src|href)\s*=\s*[""']?https?:"));
        }),

        ("Absender: Anschrift/Kontakt im Kopf, Steuer-IDs im Fuß — nur was gesetzt ist, escaped", () =>
        {
            var voll = Render(Basis(sender: new Sender(
                "Handwerkerweg 5 & Co", "20095", "Hamburg", "040 123", "info@betrieb.de",
                "DE123456789", "12/345/67890")));
            Assert.True(voll.Contains("Handwerkerweg 5 &amp; Co"));
            Assert.True(voll.Contains("20095 Hamburg"));
            Assert.True(voll.Contains("Tel. 040 123"));
            Assert.True(voll.Contains("info@betrieb.de"));
            Assert.True(voll.Contains("USt-IdNr.: DE123456789"));
            Assert.True(voll.Contains("Steuernr.: 12/345/67890"));

            var ohne = Render(Basis(sender: null));
            Assert.False(ohne.Contains("class=\"absender-zeile\""));
            Assert.False(ohne.Contains("USt-IdNr."));
        }),

        ("Rabatt: erscheint mit effektivem Preis nur wenn > 0", () =>
        {
            Assert.False(Render(Basis(discountPercent: 0)).Contains(">Rabatt</th>"));
            var mit = Render(Basis(discountPercent: 10));   // 300,00 € − 10 % = 270,00 €
            Assert.True(mit.Contains(">Rabatt</th>"));
            Assert.True(mit.Contains("10 %"));
            Assert.True(mit.Contains("270,00 €"));
        }),

        ("Preisanpassung: Zeile nur wenn > 0", () =>
        {
            Assert.False(Render(Basis(priceIndexPercent: 0)).Contains(">Preisanpassung</th>"));
            var mit = Render(Basis(priceIndexPercent: 3));
            Assert.True(mit.Contains(">Preisanpassung</th>"));
            Assert.True(mit.Contains("+3 % je Verlängerung"));
        }),

        ("Notiz: erscheint nur wenn gesetzt", () =>
        {
            Assert.False(Render(Basis(notes: null)).Contains("Hinweis</strong>"));
            Assert.True(Render(Basis(notes: "Bitte Zugang freihalten")).Contains("Bitte Zugang freihalten"));
        }),
    };
}
