using System.Text;
using Wm.Domain.Maintenance;

namespace Wm.Domain.Documents;

/// <summary>
/// AP 8.1 Schritt 3: HTML-Vorlage des Wartungsprotokolls — wird von headless
/// Chromium (Playwright, ProtocolPdfService) zu PDF gedruckt. Pure String-Erzeugung.
///
/// Sicherheits-/Korrektheitsgarantien (jede getestet):
///  * HASH-KONSISTENZ BY DESIGN: Prüfpunkte kommen als ProtocolHash.ProtocolItemContent
///    herein — derselbe Typ, über den content_hash gebildet wird. Es KANN kein
///    Mapping-Drift zwischen gehashtem und gedrucktem Inhalt entstehen. Messwerte
///    werden aus CanonicalDecimal abgeleitet (Anzeige: deutsches Komma), sodass
///    Anzeige ↔ Hash denselben Wert tragen.
///  * ESCAPING: Sämtlicher Nutzertext wird HTML-escaped. Ohne das wäre eine Notiz
///    wie "&lt;/table&gt;&lt;h1&gt;BEZAHLT&lt;/h1&gt;" eine DOKUMENTFÄLSCHUNG im
///    rechtlich relevanten PDF; injizierte &lt;img src=http://...&gt; wäre ein
///    SSRF-Kanal aus dem Render-Container.
///  * BILDER: nur image/jpeg und image/png, nur als data:-URI (Renderer braucht
///    kein Netz ⇒ SSRF unmöglich). SVG wird ABGELEHNT (kann Skripte enthalten).
///    Größenwächter 2 MB je Bild — der Job muss Thumbnails liefern (Plan:
///    "Fotos in voller Größe einbetten macht 40-MB-PDFs").
///  * SELBSTSTÄNDIG: keine externen Ressourcen, keine Skripte, System-Fonts.
///  * DRUCK: A4 via @page, Fußzeile (Hash + Erstellt-mit) auf jeder Seite,
///    break-inside:avoid auf Zeilen/Mängelkarten; Ergebnis-SYMBOLE (✓/!/–)
///    zusätzlich zur Farbe — bleibt in Graustufen-Ausdrucken lesbar.
/// </summary>
public static class ProtocolHtmlDocument
{
    public sealed record ImageRef(string MimeType, byte[] Bytes);

    public sealed record DefectView(string Description, DefectSeverity Severity,
        bool RepairRecommended, IReadOnlyList<ImageRef> Photos);

    public sealed record Model(
        string OrgName, ImageRef? Logo,
        string CustomerName, string? CustomerAddress,
        string AssetLabel, string? AssetLocation,
        string TechnicianName, DateOnly CompletedOn,
        IReadOnlyList<ProtocolHash.ProtocolItemContent> Items,
        IReadOnlyList<DefectView> Defects,
        ImageRef? Signature, string? SignerName, bool CustomerAbsent,
        string ContentHash);

    private const int MaxImageBytes = 2 * 1024 * 1024;
    private static readonly string[] AllowedMimes = ["image/jpeg", "image/png"];

    public static string Render(Model m)
    {
        var sb = new StringBuilder(16 * 1024);
        sb.Append("<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\">");
        sb.Append("<title>Wartungsprotokoll</title><style>").Append(Css).Append("</style></head><body>");

        // ---- Kopf: Logo/Betrieb, Anlage, Kunde, Datum, Techniker ----
        sb.Append("<header class=\"kopf\">");
        sb.Append(m.Logo is { } logo
            ? $"<img class=\"logo\" src=\"{DataUri(logo)}\" alt=\"{Esc(m.OrgName)}\">"
            : $"<div class=\"orgname\">{Esc(m.OrgName)}</div>");
        sb.Append("<h1>Wartungsprotokoll</h1></header>");

        sb.Append("<table class=\"meta\"><tbody>");
        MetaRow(sb, "Anlage", m.AssetLabel + (m.AssetLocation is null ? "" : " — " + m.AssetLocation));
        MetaRow(sb, "Kunde", m.CustomerName + (m.CustomerAddress is null ? "" : ", " + m.CustomerAddress));
        MetaRow(sb, "Datum", m.CompletedOn.ToString("dd.MM.yyyy"));
        MetaRow(sb, "Techniker", m.TechnicianName);
        sb.Append("</tbody></table>");

        // ---- Prüfpunkte: Reihenfolge = Position (identisch zur Hash-Kanonisierung) ----
        sb.Append("<h2>Prüfpunkte</h2><table class=\"items\"><thead><tr>")
          .Append("<th>Nr.</th><th>Prüfpunkt</th><th>Ergebnis</th><th class=\"num\">Messwert</th>")
          .Append("</tr></thead><tbody>");
        int nr = 0;
        foreach (var i in m.Items.OrderBy(i => i.Position))
        {
            nr++;
            // \u201eNicht beurteilt" ist ein EIGENER Zustand. Vorher fiel er in den
            // _-Zweig und wurde als \u201eOK" gedruckt \u2014 das Dokument bescheinigte dem
            // Kunden eine Pr\u00fcfung, die nie stattgefunden hat. (Derselbe Befund wie
            // beim Revisionshash, der ihn als \u201eok" hashte.)
            var (cls, symbol, label) = i.Result switch
            {
                ProtocolHash.ItemResult.Ok => ("ok", "\u2713", "OK"),
                ProtocolHash.ItemResult.Defect => ("mangel", "!", "Mangel"),
                ProtocolHash.ItemResult.NotApplicable => ("na", "\u2013", "n.\u00a0a."),
                _ => ("offen", "?", "Nicht gepr\u00fcft"),
            };
            sb.Append($"<tr class=\"{cls}\"><td>{nr}</td><td>{Esc(i.Label)}");
            if (!string.IsNullOrEmpty(i.Note))
                sb.Append($"<div class=\"notiz\">{Esc(i.Note)}</div>");
            sb.Append($"</td><td><span class=\"sym\">{symbol}</span> {label}</td><td class=\"num\">");
            if (i.MeasuredValue is { } v)
                sb.Append(Esc(GermanDecimal(v))).Append(i.Unit is null ? "" : "\u00a0" + Esc(i.Unit));
            sb.Append("</td></tr>");
        }
        sb.Append("</tbody></table>");

        // ---- Mängel: explizite Leer-Aussage ist rechtlich relevant ----
        sb.Append("<h2>Festgestellte Mängel</h2>");
        if (m.Defects.Count == 0)
        {
            sb.Append("<p class=\"keine-maengel\">Keine Mängel festgestellt.</p>");
        }
        else
        {
            foreach (var d in m.Defects)
            {
                var sev = d.Severity switch
                {
                    DefectSeverity.High => "hoch",
                    DefectSeverity.Low => "gering",
                    _ => "mittel",
                };
                sb.Append($"<div class=\"defekt\"><p><strong>Schweregrad {sev}</strong>");
                if (d.RepairRecommended) sb.Append(" \u00b7 Reparatur empfohlen");
                sb.Append($"</p><p>{Esc(d.Description)}</p>");
                if (d.Photos.Count > 0)
                {
                    sb.Append("<div class=\"fotos\">");
                    foreach (var p in d.Photos)
                        sb.Append($"<img src=\"{DataUri(p)}\" alt=\"Mangelfoto\">");
                    sb.Append("</div>");
                }
                sb.Append("</div>");
            }
        }

        // ---- Unterschrift ----
        sb.Append("<div class=\"signatur\">");
        if (m.CustomerAbsent)
        {
            sb.Append("<p>Kunde nicht anwesend \u2013 Unterschrift entf\u00e4llt.</p>");
        }
        else if (m.Signature is { } sig)
        {
            sb.Append($"<img class=\"sig\" src=\"{DataUri(sig)}\" alt=\"Unterschrift\">");
            if (!string.IsNullOrEmpty(m.SignerName))
                sb.Append($"<p class=\"signer\">{Esc(m.SignerName)}</p>");
        }
        sb.Append("</div>");

        // ---- Fußzeile (jede Seite): Revisions-Hash + dezentes Marketing ----
        sb.Append("<footer>Pr\u00fcfsummen-Nachweis SHA-256: <code>")
          .Append(Esc(m.ContentHash))
          .Append("</code> \u00b7 Erstellt mit Wartungsmanager</footer>");

        sb.Append("</body></html>");
        return sb.ToString();
    }

    /// <summary>Anzeige mit deutschem Komma, abgeleitet aus der KANONISCHEN Form —
    /// bewusst ohne CultureInfo (keine ICU-Abhängigkeit, deterministisch).</summary>
    internal static string GermanDecimal(decimal v)
        => ProtocolHash.CanonicalDecimal(v).Replace('.', ',');

    internal static string DataUri(ImageRef img)
    {
        if (!AllowedMimes.Contains(img.MimeType))
            throw new ArgumentException(
                $"Bildtyp '{img.MimeType}' ist nicht erlaubt (nur JPEG/PNG; SVG kann Skripte enthalten).");
        if (img.Bytes.Length > MaxImageBytes)
            throw new ArgumentException(
                $"Bild ist {img.Bytes.Length / 1024} KB groß — der Render-Job muss Thumbnails liefern (max. 2 MB).");
        return $"data:{img.MimeType};base64,{Convert.ToBase64String(img.Bytes)}";
    }

    internal static string Esc(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            sb.Append(c switch
            {
                '&' => "&amp;", '<' => "&lt;", '>' => "&gt;",
                '"' => "&quot;", '\'' => "&#39;",
                _ => c.ToString(),
            });
        return sb.ToString();
    }

    private static void MetaRow(StringBuilder sb, string label, string value)
        => sb.Append($"<tr><th>{label}</th><td>{Esc(value)}</td></tr>");

    private const string Css = """
        @page { size: A4; margin: 18mm 16mm 24mm 16mm; }
        * { box-sizing: border-box; }
        body { font-family: system-ui, 'Segoe UI', Arial, sans-serif; font-size: 10.5pt;
               color: #1c2126; margin: 0; }
        .kopf { display: flex; justify-content: space-between; align-items: center; }
        .logo { max-height: 18mm; max-width: 60mm; }
        .orgname { font-size: 14pt; font-weight: 700; }
        h1 { font-size: 16pt; margin: 0; }
        h2 { font-size: 12pt; margin: 8mm 0 2mm; border-bottom: 1px solid #d8dde2; }
        table { width: 100%; border-collapse: collapse; }
        .meta th { text-align: left; width: 28mm; padding: 1mm 2mm 1mm 0; color: #5b6672;
                   font-weight: 500; vertical-align: top; }
        .meta td { padding: 1mm 0; }
        .items th, .items td { border-bottom: 1px solid #e3e7ea; padding: 1.6mm 2mm;
                               text-align: left; vertical-align: top; }
        .items tr { break-inside: avoid; }
        .items .num { text-align: right; white-space: nowrap; }
        .sym { display: inline-block; width: 4mm; font-weight: 700; }
        tr.ok .sym { color: #2e8b46; } tr.mangel .sym { color: #c23b2e; }
        tr.mangel td { background: #fdf3f2; }
        tr.na { color: #5b6672; }
        /* Nicht beurteilt: Farbe UND Text (Design-Regel 2) — nie stillschweigend als OK. */
        tr.offen .sym { color: #8a6d1f; } tr.offen td { background: #fdf8e8; }
        .notiz { color: #5b6672; font-size: 9pt; margin-top: 0.5mm; white-space: pre-wrap; }
        .keine-maengel { color: #2e8b46; font-weight: 600; }
        .defekt { border: 1px solid #e3b6b1; background: #fdf3f2; border-radius: 2mm;
                  padding: 3mm; margin: 2mm 0; break-inside: avoid; }
        .fotos img { max-height: 45mm; max-width: 60mm; margin: 1mm 2mm 0 0;
                     border: 1px solid #d8dde2; }
        .signatur { margin-top: 10mm; break-inside: avoid; }
        .sig { max-height: 25mm; border-bottom: 1px solid #1c2126; }
        .signer { margin: 1mm 0 0; color: #5b6672; font-size: 9pt; }
        footer { position: fixed; bottom: -16mm; left: 0; right: 0; font-size: 7.5pt;
                 color: #98a2ac; border-top: 1px solid #e3e7ea; padding-top: 1mm; }
        footer code { font-family: 'Courier New', monospace; font-size: 7pt; }
        """;
}
