using System.Globalization;
using System.Text;
using Wm.Infrastructure.Repositories;

namespace Wm.Infrastructure.Pdf;

/// <summary>
/// ADR-0042 — HTML-Vorlage der DSGVO-Auskunft (Art. 15) EINES Kunden, gedruckt via
/// headless Chromium (NodePlaywrightPdfRenderer, dieselbe HTML→PDF-Brücke wie das
/// Protokoll-PDF). Reine String-Erzeugung über den Export-Graph (CustomerExport),
/// den bereits der JSON-Export liefert — gleiche Datenbasis, andere Darstellung.
///
/// Garantien:
///  * ESCAPING: sämtlicher Nutzer-/Kundentext wird HTML-escaped — eine Notiz wie
///    „&lt;h1&gt;…&lt;/h1&gt;" darf das rechtlich relevante Auskunfts-PDF nicht fälschen.
///  * SELBSTSTÄNDIG: keine externen Ressourcen, keine Skripte, keine Bilder (der Export
///    trägt nur Foto-ZAHLEN, keine Binärdaten) ⇒ kein Netz, kein SSRF im Render-Container.
///  * DRUCK: A4 via @page, Fußzeile (Stichtag + „Erstellt mit Wartungsmanager") je Seite,
///    break-inside:avoid auf Karten/Zeilen.
/// </summary>
public static class CustomerExportHtmlDocument
{
    public static string Render(CustomerExport e, string orgName)
    {
        var sb = new StringBuilder(16 * 1024);
        sb.Append("<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\">");
        sb.Append("<title>DSGVO-Auskunft</title><style>").Append(Css).Append("</style></head><body>");

        // ---- Kopf ----
        sb.Append("<header class=\"kopf\"><div class=\"orgname\">").Append(Esc(orgName)).Append("</div>");
        sb.Append("<h1>Datenauskunft nach Art. 15 DSGVO</h1></header>");
        sb.Append("<p class=\"intro\">Diese Auskunft enthält den bei <strong>").Append(Esc(orgName))
          .Append("</strong> gespeicherten personenbezogenen Datenbestand der unten genannten Person. ")
          .Append("Erstellt am ").Append(Esc(DateTime(e.ExportedAt))).Append(".</p>");

        // ---- Stammdaten ----
        sb.Append("<h2>Stammdaten</h2><table class=\"meta\"><tbody>");
        var c = e.Customer;
        MetaRow(sb, "Name", c.DisplayName);
        MetaRow(sb, "E-Mail", c.Email);
        MetaRow(sb, "Telefon", c.Phone);
        MetaRow(sb, "Anschrift", JoinAddress(c.Street, c.PostalCode, c.City));
        MetaRow(sb, "Notizen", c.Notes);
        MetaRow(sb, "E-Mail-Einwilligung", c.EmailConsent
            ? "erteilt" + (c.EmailConsentAt is { } at ? " am " + DateOnlyStr(at) : "")
            : "nicht erteilt");
        MetaRow(sb, "Angelegt am", DateOnlyStr(c.CreatedAt));
        if (c.DeletedAt is { } del) MetaRow(sb, "Gelöscht am", DateOnlyStr(del));
        sb.Append("</tbody></table>");

        // ---- Objekte & Anlagen ----
        sb.Append("<h2>Objekte &amp; Anlagen</h2>");
        if (e.Properties.Count == 0)
            sb.Append("<p class=\"leer\">Keine Objekte hinterlegt.</p>");
        foreach (var p in e.Properties)
        {
            sb.Append("<div class=\"karte\"><p class=\"kartenkopf\">").Append(Esc(p.Label)).Append("</p>");
            sb.Append("<table class=\"meta\"><tbody>");
            MetaRow(sb, "Adresse", JoinAddress(p.Street, p.PostalCode, p.City));
            MetaRow(sb, "Zugangshinweise", p.AccessNotes);
            sb.Append("</tbody></table>");
            if (p.Assets.Count > 0)
            {
                sb.Append("<table class=\"liste\"><thead><tr><th>Anlage</th><th>Hersteller</th>")
                  .Append("<th>Modell</th><th>Seriennr.</th><th>Einbau</th></tr></thead><tbody>");
                foreach (var a in p.Assets)
                    sb.Append("<tr><td>").Append(Esc(a.Label)).Append("</td><td>").Append(Esc(a.Manufacturer))
                      .Append("</td><td>").Append(Esc(a.Model)).Append("</td><td>").Append(Esc(a.SerialNumber))
                      .Append("</td><td>").Append(a.InstalledOn is { } d ? Esc(d.ToString("dd.MM.yyyy")) : "")
                      .Append("</td></tr>");
                sb.Append("</tbody></table>");
            }
            sb.Append("</div>");
        }

        // ---- Wartungshistorie ----
        sb.Append("<h2>Wartungshistorie</h2>");
        if (e.MaintenanceHistory.Count == 0)
            sb.Append("<p class=\"leer\">Keine Wartungsprotokolle vorhanden.</p>");
        foreach (var pr in e.MaintenanceHistory)
        {
            sb.Append("<div class=\"karte\"><p class=\"kartenkopf\">")
              .Append(Esc(pr.AssetLabel ?? "Anlage")).Append(" · ").Append(Esc(StatusLabel(pr.Status)))
              .Append(pr.CompletedAt is { } cp ? " · " + Esc(DateOnlyStr(cp)) : "").Append("</p>");
            sb.Append("<table class=\"meta\"><tbody>");
            MetaRow(sb, "Unterschrift", pr.CustomerAbsent ? "Kunde nicht anwesend"
                : (pr.HasSignature ? "vorhanden" + (pr.SignerName is { } s ? " (" + s + ")" : "") : "keine"));
            sb.Append("</tbody></table>");
            if (pr.Items.Count > 0)
            {
                sb.Append("<table class=\"liste\"><thead><tr><th>Nr.</th><th>Prüfpunkt</th><th>Ergebnis</th>")
                  .Append("<th class=\"num\">Messwert</th><th>Mangel / Notiz</th></tr></thead><tbody>");
                foreach (var it in pr.Items)
                {
                    sb.Append("<tr><td>").Append(it.Position).Append("</td><td>").Append(Esc(it.Label))
                      .Append("</td><td>").Append(Esc(it.Result)).Append("</td><td class=\"num\">")
                      .Append(it.MeasuredValue is { } mv ? Esc(German(mv)) : "")
                      .Append(it.Unit is null ? "" : " " + Esc(it.Unit)).Append("</td><td>");
                    if (!string.IsNullOrEmpty(it.DefectDescription))
                        sb.Append("<strong>Mangel:</strong> ").Append(Esc(it.DefectDescription));
                    if (!string.IsNullOrEmpty(it.Note))
                        sb.Append(string.IsNullOrEmpty(it.DefectDescription) ? "" : "<br>").Append(Esc(it.Note));
                    if (it.PhotoCount > 0)
                        sb.Append(" <span class=\"fotos\">(").Append(it.PhotoCount)
                          .Append(it.PhotoCount == 1 ? " Foto" : " Fotos").Append(")</span>");
                    sb.Append("</td></tr>");
                }
                sb.Append("</tbody></table>");
            }
            sb.Append("</div>");
        }

        // ---- Versandjournal ----
        sb.Append("<h2>Versandjournal (E-Mail)</h2>");
        if (e.Notifications.Count == 0)
            sb.Append("<p class=\"leer\">Keine Nachrichten versendet.</p>");
        else
        {
            sb.Append("<table class=\"liste\"><thead><tr><th>Vorlage</th><th>Empfänger</th><th>Typ</th>")
              .Append("<th>Status</th><th>Erstellt</th><th>Gesendet</th></tr></thead><tbody>");
            foreach (var n in e.Notifications)
                sb.Append("<tr><td>").Append(Esc(n.Template)).Append("</td><td>").Append(Esc(n.RecipientEmail))
                  .Append("</td><td>").Append(n.IsExternal ? "extern" : "intern").Append("</td><td>")
                  .Append(Esc(n.Status)).Append("</td><td>").Append(Esc(DateOnlyStr(n.CreatedAt)))
                  .Append("</td><td>").Append(n.SentAt is { } st ? Esc(DateOnlyStr(st)) : "").Append("</td></tr>");
            sb.Append("</tbody></table>");
        }

        sb.Append("<footer>DSGVO-Auskunft (Art. 15) · Stichtag ").Append(Esc(DateOnlyStr(e.ExportedAt)))
          .Append(" · Erstellt mit Wartungsmanager</footer>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string StatusLabel(string s) => s.ToLowerInvariant() switch
    {
        "completed" => "abgeschlossen",
        "draft" => "Entwurf",
        _ => s,
    };

    private static string JoinAddress(string? street, string? plz, string? city)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(street)) parts.Add(street!);
        var ort = string.Join(' ', new[] { plz, city }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (!string.IsNullOrWhiteSpace(ort)) parts.Add(ort);
        return string.Join(", ", parts);
    }

    private static string German(decimal v)
        => v.ToString("0.############", CultureInfo.InvariantCulture).Replace('.', ',');

    // Kalendertag im BERLINER Maßstab (WmZone) — wie jedes andere Dokument (Invoice/Quote/Contract/
    // Protokoll-PDF). Vorher UTC ⇒ ein Vorgang aus der ersten Nachtstunde des Tages (Berlin) erschien
    // in der DSGVO-Auskunft (Art. 15) um einen Tag zu früh, widersprüchlich zum operativen Datensatz.
    private static string DateOnlyStr(DateTimeOffset d) =>
        Wm.Domain.Common.WmZone.LocalDate(d).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    private static string DateTime(DateTimeOffset d) => d.UtcDateTime.ToString("dd.MM.yyyy HH:mm 'UTC'");

    private static void MetaRow(StringBuilder sb, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;   // leere Felder weglassen (kürzeres PDF)
        sb.Append("<tr><th>").Append(Esc(label)).Append("</th><td>").Append(Esc(value)).Append("</td></tr>");
    }

    internal static string Esc(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s)
            sb.Append(ch switch
            {
                '&' => "&amp;", '<' => "&lt;", '>' => "&gt;",
                '"' => "&quot;", '\'' => "&#39;",
                _ => ch.ToString(),
            });
        return sb.ToString();
    }

    private const string Css = """
        @page { size: A4; margin: 18mm 16mm 24mm 16mm; }
        * { box-sizing: border-box; }
        body { font-family: system-ui, 'Segoe UI', Arial, sans-serif; font-size: 10pt;
               color: #1c2126; margin: 0; }
        .kopf { display: flex; justify-content: space-between; align-items: baseline; }
        .orgname { font-size: 13pt; font-weight: 700; }
        h1 { font-size: 15pt; margin: 0; }
        h2 { font-size: 12pt; margin: 7mm 0 2mm; border-bottom: 1px solid #d8dde2; padding-bottom: 1mm; }
        .intro { color: #3a444e; margin: 3mm 0 0; }
        table { width: 100%; border-collapse: collapse; }
        .meta th { text-align: left; width: 34mm; padding: 1mm 2mm 1mm 0; color: #5b6672;
                   font-weight: 500; vertical-align: top; }
        .meta td { padding: 1mm 0; }
        .karte { border: 1px solid #e3e7ea; border-radius: 2mm; padding: 3mm; margin: 2mm 0;
                 break-inside: avoid; }
        .kartenkopf { font-weight: 700; margin: 0 0 1mm; }
        .liste th, .liste td { border-bottom: 1px solid #e3e7ea; padding: 1.4mm 2mm; text-align: left;
                               vertical-align: top; font-size: 9pt; }
        .liste .num { text-align: right; white-space: nowrap; }
        .fotos { color: #5b6672; }
        .leer { color: #5b6672; }
        footer { position: fixed; bottom: -16mm; left: 0; right: 0; font-size: 7.5pt;
                 color: #98a2ac; border-top: 1px solid #e3e7ea; padding-top: 1mm; }
        """;
}
