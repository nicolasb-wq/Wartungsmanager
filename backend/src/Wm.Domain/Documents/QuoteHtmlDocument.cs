using System.Globalization;
using System.Text;
using Wm.Domain.Sales;

namespace Wm.Domain.Documents;

/// <summary>
/// D1b — HTML-Vorlage eines Angebots; wird von headless Chromium (Playwright,
/// QuotePdfService) zu PDF gedruckt. Reine String-Erzeugung, dieselben Garantien
/// wie das Protokoll-Dokument:
///  * ESCAPING: sämtlicher Nutzertext (Betreff, Notiz, Positionsbeschreibung,
///    Kunde) wird HTML-escaped — sonst wäre eine Beschreibung wie
///    „&lt;/table&gt;&lt;h1&gt;GRATIS&lt;/h1&gt;" eine Dokumentfälschung im PDF.
///  * SELBSTSTÄNDIG: keine externen Ressourcen/Skripte, System-Fonts, A4 via @page.
///  * ENTWURF-KENNZEICHNUNG: solange das Angebot im Status „Entwurf" ist, trägt das
///    PDF sichtbar einen Wasserzeichen-/Kopfhinweis ENTWURF, damit ein Rohentwurf
///    nicht versehentlich als verbindliches Angebot beim Kunden landet.
///  * GELD deterministisch in ganzen Cent formatiert (deutsches Format „1.234,56 €"),
///    ohne CultureInfo-Abhängigkeit — Anzeige ↔ gespeicherte Summe identisch.
/// Die Summen kommen NICHT roh herein, sondern werden hier aus denselben
/// <see cref="QuoteMath"/>-Funktionen abgeleitet wie im Backend/Frontend — eine
/// Rundungsquelle für alle.
/// </summary>
public static class QuoteHtmlDocument
{
    public sealed record LineView(string Description, decimal Quantity, int UnitPriceCents);

    /// <summary>D1c — Absenderangaben des Betriebs; alle optional, nur Gesetztes wird gedruckt.</summary>
    public sealed record Sender(
        string? Street, string? PostalCode, string? City,
        string? Phone, string? Email, string? VatId, string? TaxNumber);

    public sealed record Model(
        string OrgName,
        int Number, bool IsDraft, DateOnly CreatedOn,
        string CustomerName, string? CustomerAddress,
        string? Title, string? Notes,
        int TaxRatePercent, bool SmallBusiness,
        IReadOnlyList<LineView> Lines,
        Sender? Sender = null);

    public static string Render(Model m)
    {
        var subtotal = QuoteMath.SubtotalCents(m.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
        var tax = QuoteMath.TaxCents(subtotal, m.TaxRatePercent, m.SmallBusiness);
        var gross = QuoteMath.GrossCents(subtotal, m.TaxRatePercent, m.SmallBusiness);

        var sb = new StringBuilder(8 * 1024);
        sb.Append("<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\">");
        sb.Append("<title>Angebot</title><style>").Append(Css).Append("</style></head><body>");

        if (m.IsDraft) sb.Append("<div class=\"entwurf\">ENTWURF</div>");

        // ---- Kopf: Betrieb (+ Anschrift/Kontakt) + Dokumenttitel ----
        sb.Append("<header class=\"kopf\">");
        sb.Append("<div class=\"absender\">");
        sb.Append($"<div class=\"orgname\">{Esc(m.OrgName)}</div>");
        var s = m.Sender;
        if (s is not null)
        {
            AppendSenderLine(sb, s.Street);
            AppendSenderLine(sb, CityLine(s.PostalCode, s.City));
            AppendSenderLine(sb, s.Phone is null ? null : "Tel. " + s.Phone);
            AppendSenderLine(sb, s.Email);
        }
        sb.Append("</div>");
        sb.Append($"<div class=\"doktitel\"><h1>Angebot</h1><div class=\"nr\">Nr. {m.Number}</div></div>");
        sb.Append("</header>");

        // ---- Empfänger + Meta ----
        sb.Append("<table class=\"meta\"><tbody>");
        MetaRow(sb, "Kunde", m.CustomerName + (m.CustomerAddress is null ? "" : ", " + m.CustomerAddress));
        MetaRow(sb, "Datum", m.CreatedOn.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(m.Title)) MetaRow(sb, "Betreff", m.Title!);
        sb.Append("</tbody></table>");

        // ---- Positionen ----
        sb.Append("<table class=\"pos\"><thead><tr>")
          .Append("<th class=\"c-nr\">Pos.</th><th>Beschreibung</th>")
          .Append("<th class=\"num\">Menge</th><th class=\"num\">Einzel (netto)</th><th class=\"num\">Summe (netto)</th>")
          .Append("</tr></thead><tbody>");
        int nr = 0;
        foreach (var l in m.Lines)
        {
            nr++;
            var line = QuoteMath.LineCents(l.Quantity, l.UnitPriceCents);
            sb.Append($"<tr><td class=\"c-nr\">{nr}</td><td>{Esc(l.Description)}</td>")
              .Append($"<td class=\"num\">{Esc(GermanQuantity(l.Quantity))}</td>")
              .Append($"<td class=\"num\">{Esc(FormatEuro(l.UnitPriceCents))}</td>")
              .Append($"<td class=\"num\">{Esc(FormatEuro(line))}</td></tr>");
        }
        if (m.Lines.Count == 0)
            sb.Append("<tr><td colspan=\"5\" class=\"leer\">Keine Positionen.</td></tr>");
        sb.Append("</tbody></table>");

        // ---- Summen ----
        sb.Append("<table class=\"summen\"><tbody>");
        SumRow(sb, "Netto", FormatEuro(subtotal), false);
        if (m.SmallBusiness)
            sb.Append("<tr><td class=\"hinweis\" colspan=\"2\">Im ausgewiesenen Betrag ist gemäß "
                + "§ 19 UStG (Kleinunternehmer) keine Umsatzsteuer enthalten.</td></tr>");
        else
            SumRow(sb, $"zzgl. MwSt {m.TaxRatePercent} %", FormatEuro(tax), false);
        SumRow(sb, "Gesamt (brutto)", FormatEuro(gross), true);
        sb.Append("</tbody></table>");

        // ---- Notiz ----
        if (!string.IsNullOrWhiteSpace(m.Notes))
            sb.Append($"<div class=\"notiz\"><strong>Hinweis</strong><p>{Esc(m.Notes!)}</p></div>");

        // ---- Fußzeile: Steuer-Identität (falls gesetzt) + dezentes Marketing ----
        var steuer = new[]
        {
            m.Sender?.VatId is { } v ? "USt-IdNr.: " + v : null,
            m.Sender?.TaxNumber is { } t ? "Steuernr.: " + t : null,
        }.Where(x => x is not null).Select(x => Esc(x!)).ToArray();
        sb.Append("<footer>");
        if (steuer.Length > 0) sb.Append(string.Join(" · ", steuer)).Append(" · ");
        sb.Append("Erstellt mit Wartungsmanager</footer>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static void AppendSenderLine(StringBuilder sb, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            sb.Append($"<div class=\"absender-zeile\">{Esc(value)}</div>");
    }

    private static string? CityLine(string? plz, string? city)
    {
        var s = string.Join(" ", new[] { plz, city }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return s.Length == 0 ? null : s;
    }

    /// <summary>Menge deutsch: ganze Zahlen ohne Nachkomma, sonst mit Komma und ohne
    /// überflüssige Nullen (2 → „2", 1,50 → „1,5"). Deterministisch, ohne CultureInfo.</summary>
    internal static string GermanQuantity(decimal q)
    {
        var s = q.ToString("0.##", CultureInfo.InvariantCulture);
        return s.Replace('.', ',');
    }

    /// <summary>Cent → deutsches Euro-Format „1.234,56 €" (Tausenderpunkt, Dezimalkomma),
    /// deterministisch ohne CultureInfo.</summary>
    internal static string FormatEuro(long cents)
    {
        bool neg = cents < 0;
        long abs = Math.Abs(cents);
        long euros = abs / 100;
        int rest = (int)(abs % 100);

        var digits = euros.ToString(CultureInfo.InvariantCulture);
        var grouped = new StringBuilder(digits.Length + digits.Length / 3);
        for (int i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % 3 == 0) grouped.Append('.');
            grouped.Append(digits[i]);
        }
        return (neg ? "-" : "") + grouped + "," + rest.ToString("00", CultureInfo.InvariantCulture) + " €";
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

    private static void SumRow(StringBuilder sb, string label, string value, bool bold)
        => sb.Append($"<tr class=\"{(bold ? "gesamt" : "")}\"><td class=\"lbl\">{Esc(label)}</td>"
            + $"<td class=\"num\">{Esc(value)}</td></tr>");

    private const string Css = """
        @page { size: A4; margin: 18mm 16mm 24mm 16mm; }
        * { box-sizing: border-box; }
        body { font-family: system-ui, 'Segoe UI', Arial, sans-serif; font-size: 10.5pt;
               color: #1c2126; margin: 0; }
        .entwurf { position: fixed; top: 40mm; left: 0; right: 0; text-align: center;
                   font-size: 60pt; font-weight: 800; letter-spacing: 6pt;
                   color: rgba(194,59,46,0.10); transform: rotate(-24deg); z-index: 0; }
        .kopf { display: flex; justify-content: space-between; align-items: flex-start; }
        .orgname { font-size: 14pt; font-weight: 700; }
        .absender-zeile { font-size: 9pt; color: #5b6672; margin-top: 0.5mm; }
        .doktitel { text-align: right; }
        h1 { font-size: 16pt; margin: 0; }
        .nr { color: #5b6672; }
        table { width: 100%; border-collapse: collapse; }
        .meta { margin-top: 8mm; }
        .meta th { text-align: left; width: 28mm; padding: 1mm 2mm 1mm 0; color: #5b6672;
                   font-weight: 500; vertical-align: top; }
        .meta td { padding: 1mm 0; }
        .pos { margin-top: 8mm; }
        .pos th, .pos td { border-bottom: 1px solid #e3e7ea; padding: 1.6mm 2mm;
                           text-align: left; vertical-align: top; }
        .pos thead th { border-bottom: 1.5px solid #c8ced4; color: #5b6672; }
        .pos tr { break-inside: avoid; }
        .num { text-align: right; white-space: nowrap; }
        .c-nr { width: 10mm; }
        .leer { color: #5b6672; }
        .summen { margin-top: 4mm; width: 70mm; margin-left: auto; }
        .summen td { padding: 1mm 2mm; }
        .summen .lbl { color: #5b6672; }
        .summen tr.gesamt td { border-top: 1.5px solid #c8ced4; font-weight: 700; color: #1c2126; }
        .summen .hinweis { color: #5b6672; font-size: 9pt; font-style: italic;
                           padding: 1mm 0; text-align: left; }
        .notiz { margin-top: 8mm; border: 1px solid #e3e7ea; border-radius: 2mm;
                 padding: 3mm; break-inside: avoid; }
        .notiz p { margin: 1mm 0 0; white-space: pre-wrap; }
        footer { position: fixed; bottom: -16mm; left: 0; right: 0; font-size: 7.5pt;
                 color: #98a2ac; border-top: 1px solid #e3e7ea; padding-top: 1mm; }
        """;
}
