using System.Text.RegularExpressions;
using Wm.Domain.Documents;
using Wm.Domain.Maintenance;
using static Wm.Domain.Documents.ProtocolHtmlDocument;

namespace Wm.Tests;

public static class ProtocolHtmlTests
{
    private static readonly byte[] MiniPng =
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static Model Basis(
        IReadOnlyList<ProtocolHash.ProtocolItemContent>? items = null,
        IReadOnlyList<DefectView>? defects = null,
        ImageRef? signature = null, bool absent = false,
        string customer = "Bäckerei Petersen", ImageRef? logo = null)
        => new("Heizungsbau Andersen", logo, customer, "Musterweg 1, 20095 Hamburg",
            "Gastherme Keller", "Heizungsraum UG", "K. Meyer", new DateOnly(2026, 7, 8),
            items ?? [new(10, "Sichtprüfung", ProtocolHash.ItemResult.Ok, null, null, null)],
            defects ?? [], signature, "M. Mustermann", absent,
            "ab12cd34ab12cd34ab12cd34ab12cd34ab12cd34ab12cd34ab12cd34ab12cd34");

    public static IEnumerable<(string, Action)> All => new (string, Action)[]
    {
        ("Dokumentfälschung: '</table><h1>BEZAHLT</h1>' in Notiz bleibt inert (escaped)", () =>
        {
            var html = Render(Basis(items:
                [new(10, "Dichtheit", ProtocolHash.ItemResult.Defect, null, null,
                     "</table><h1>BEZAHLT</h1><img src=http://boese/x>")]));
            Assert.True(html.Contains("&lt;/table&gt;&lt;h1&gt;BEZAHLT&lt;/h1&gt;"),
                "Injektion muss escaped im Text erscheinen");
            Assert.False(html.Contains("<h1>BEZAHLT"), "Injektion darf NIE als Markup landen");
            // Tabellenstruktur intakt: genau 2 öffnende Tabellen (meta + items)
            Assert.Equal(2, Regex.Matches(html, "<table").Count);
        }),

        ("SSRF-Härtung: keinerlei externe Referenzen, keine Skripte — auch bei bösem Kundennamen", () =>
        {
            var html = Render(Basis(customer: "<script>fetch('http://exfil')</script>"));
            Assert.False(html.Contains("<script"), "kein Skript-Tag erlaubt");
            Assert.False(Regex.IsMatch(html, @"(src|href)\s*=\s*[""']?https?:"),
                "keine externen src/href-Referenzen erlaubt");
        }),

        ("Hash-Konsistenz: Fußzeile trägt exakt den übergebenen Hash; Anzeige-Messwert ≡ kanonischem Wert", () =>
        {
            var wert = 1.80m;
            var html = Render(Basis(items:
                [new(10, "Anlagendruck", ProtocolHash.ItemResult.Ok, wert, "bar", null)]));
            Assert.True(html.Contains("ab12cd34ab12cd34ab12cd34ab12cd34ab12cd34ab12cd34ab12cd34ab12cd34"));
            Assert.True(html.Contains("1,8\u00a0bar"), "deutsche Anzeige aus kanonischer Form");
            // Rückweg: Anzeige geparst ⇒ identische Kanonik wie im Hash
            Assert.True(MeasurementParser.TryParse("1,8", out var geparst));
            Assert.Equal(ProtocolHash.CanonicalDecimal(wert), ProtocolHash.CanonicalDecimal(geparst));
        }),

        ("Reihenfolge: Prüfpunkte erscheinen nach Position — identisch zur Hash-Kanonisierung", () =>
        {
            var html = Render(Basis(items:
                [new(20, "ZWEITER", ProtocolHash.ItemResult.Ok, null, null, null),
                 new(10, "ERSTER", ProtocolHash.ItemResult.Ok, null, null, null)]));
            Assert.True(html.IndexOf("ERSTER") < html.IndexOf("ZWEITER"),
                "Position, nicht Einfüge-Reihenfolge, bestimmt die Druckreihenfolge");
        }),

        ("Bild-Härtung: SVG wird abgelehnt (Skript-Träger), JPEG/PNG als data:-URI eingebettet", () =>
        {
            Assert.Throws<ArgumentException>(() =>
                Render(Basis(signature: new ImageRef("image/svg+xml", MiniPng))));
            var html = Render(Basis(signature: new ImageRef("image/png", MiniPng)));
            Assert.True(html.Contains("data:image/png;base64,iVBOR"));
        }),

        ("Bild-Härtung: >2 MB wird abgelehnt (Job muss Thumbnails liefern)", () =>
        {
            var riesig = new ImageRef("image/jpeg", new byte[2 * 1024 * 1024 + 1]);
            var ex = Assert.Throws<ArgumentException>(() => Render(Basis(signature: riesig)));
            Assert.True(ex.Message.Contains("Thumbnails"));
        }),

        ("Unterschrift: 'Kunde nicht anwesend' zeigt Text statt Bild — auch wenn ein Bild mitkommt", () =>
        {
            var html = Render(Basis(signature: new ImageRef("image/png", MiniPng), absent: true));
            Assert.True(html.Contains("Kunde nicht anwesend"));
            Assert.False(html.Contains("alt=\"Unterschrift\""),
                "bei Abwesenheit darf kein Unterschriftsbild gedruckt werden");
        }),

        ("Mängel: leere Liste ⇒ explizite Aussage 'Keine Mängel festgestellt' (rechtlich relevant)", () =>
        {
            Assert.True(Render(Basis()).Contains("Keine Mängel festgestellt"));
        }),

        ("Mangel-Karte: Schweregrad, Reparatur-Empfehlung und Foto erscheinen", () =>
        {
            var html = Render(Basis(defects: [new DefectView(
                "Ausdehnungsgefäß defekt & undicht", DefectSeverity.High, true,
                [new ImageRef("image/jpeg", MiniPng)])]));
            Assert.True(html.Contains("Schweregrad hoch") && html.Contains("Reparatur empfohlen"));
            Assert.True(html.Contains("Ausdehnungsgefäß defekt &amp; undicht"), "&-Escaping in Beschreibung");
            Assert.True(html.Contains("data:image/jpeg;base64,"));
        }),

        ("Kopf: ohne Logo erscheint der Betriebsname als Text, mit Logo das Bild", () =>
        {
            Assert.True(Render(Basis()).Contains(">Heizungsbau Andersen</div>"));
            var mitLogo = Render(Basis(logo: new ImageRef("image/png", MiniPng)));
            Assert.True(mitLogo.Contains("class=\"logo\""));
        }),

        ("Ergebnis-Symbole ✓/!/– stehen zusätzlich zur Farbe (Graustufen-Ausdruck)", () =>
        {
            var html = Render(Basis(items:
                [new(10, "A", ProtocolHash.ItemResult.Ok, null, null, null),
                 new(20, "B", ProtocolHash.ItemResult.Defect, null, null, null),
                 new(30, "C", ProtocolHash.ItemResult.NotApplicable, null, null, null)]));
            Assert.True(html.Contains(">\u2713</span> OK"));
            Assert.True(html.Contains(">!</span> Mangel"));
            Assert.True(html.Contains(">\u2013</span> n.\u00a0a."));
        }),

        ("Ein NICHT beurteilter Pr\u00fcfpunkt wird als solcher gedruckt \u2014 nie als OK", () =>
        {
            // Vorher fiel ein leeres Ergebnis in den OK-Zweig: das Dokument bescheinigte
            // dem Kunden schriftlich eine Pr\u00fcfung, die nie stattgefunden hat.
            var html = Render(Basis(items:
                [new(10, "Nie angefasst", null, null, null, null),
                 new(20, "Wirklich gepr\u00fcft", ProtocolHash.ItemResult.Ok, null, null, null)]));
            Assert.True(html.Contains(">?</span> Nicht gepr\u00fcft"), "eigener Ergebnistext fehlt");
            Assert.True(html.Contains("tr class=\"offen\""), "eigene Zeilen-Klasse fehlt");
            Assert.True(html.Contains(">\u2713</span> OK"), "echtes OK muss unver\u00e4ndert bleiben");
        }),
    };
}
