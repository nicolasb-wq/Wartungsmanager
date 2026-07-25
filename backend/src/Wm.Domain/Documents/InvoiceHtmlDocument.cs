using System.Globalization;
using System.Text;
using Wm.Domain.Sales;

namespace Wm.Domain.Documents;

/// <summary>
/// D2b — HTML-Vorlage einer Rechnung; wird von headless Chromium (InvoicePdfService)
/// zu PDF gedruckt. Wie das Angebots-Dokument: alle Nutzertexte HTML-escaped,
/// selbstständig (keine externen Ressourcen/Skripte), A4. Zusätzlich zum Angebot:
/// Rechnungsdatum + Fälligkeit, Bankverbindung/Zahlungshinweis, und Wasserzeichen
/// ENTWURF (Entwurf) bzw. STORNIERT (storniert). Summen über dieselbe
/// <see cref="QuoteMath"/> wie Angebot/Repo (eine Rundungsquelle).
/// </summary>
public static class InvoiceHtmlDocument
{
    public sealed record LineView(string Description, decimal Quantity, int UnitPriceCents);
    public sealed record Sender(
        string? Street, string? PostalCode, string? City,
        string? Phone, string? Email, string? VatId, string? TaxNumber);
    public sealed record Bank(string? Iban, string? Bic, string? BankName);

    public sealed record Model(
        string OrgName,
        int? Number, bool IsDraft, bool IsCancelled, bool IsPaid,
        DateOnly CreatedOn, DateOnly? IssuedOn, DateOnly? DueOn, DateOnly? PaidOn,
        string CustomerName, string? CustomerAddress,
        string? Title, string? Notes,
        int TaxRatePercent, bool SmallBusiness,
        IReadOnlyList<LineView> Lines,
        Sender? Sender = null, Bank? Bank = null);

    public static string Render(Model m)
    {
        var subtotal = QuoteMath.SubtotalCents(m.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
        var tax = QuoteMath.TaxCents(subtotal, m.TaxRatePercent, m.SmallBusiness);
        var gross = QuoteMath.GrossCents(subtotal, m.TaxRatePercent, m.SmallBusiness);

        var sb = new StringBuilder(8 * 1024);
        sb.Append("<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\">");
        sb.Append("<title>Rechnung</title><style>").Append(Css).Append("</style></head><body>");

        if (m.IsDraft) sb.Append("<div class=\"stempel\">ENTWURF</div>");
        else if (m.IsCancelled) sb.Append("<div class=\"stempel storno\">STORNIERT</div>");

        // ---- Kopf: Betrieb (+ Anschrift/Kontakt) + Dokumenttitel ----
        sb.Append("<header class=\"kopf\">");
        sb.Append("<div class=\"absender\">");
        sb.Append($"<div class=\"orgname\">{Esc(m.OrgName)}</div>");
        if (m.Sender is { } s)
        {
            Line(sb, s.Street);
            Line(sb, CityLine(s.PostalCode, s.City));
            Line(sb, s.Phone is null ? null : "Tel. " + s.Phone);
            Line(sb, s.Email);
        }
        sb.Append("</div>");
        sb.Append("<div class=\"doktitel\"><h1>Rechnung</h1><div class=\"nr\">")
          .Append(m.Number is { } n ? "Nr. " + n : "(Entwurf)").Append("</div></div>");
        sb.Append("</header>");

        // ---- Empfänger + Meta ----
        sb.Append("<table class=\"meta\"><tbody>");
        MetaRow(sb, "Kunde", m.CustomerName + (m.CustomerAddress is null ? "" : ", " + m.CustomerAddress));
        MetaRow(sb, "Rechnungsdatum", m.IssuedOn is { } io ? Date(io) : "—");
        if (m.DueOn is { } d) MetaRow(sb, "Fällig bis", Date(d));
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

        // ---- Zahlungshinweis / Bankverbindung ----
        sb.Append("<div class=\"zahlung\">");
        if (m.IsPaid && m.PaidOn is { } po)
        {
            sb.Append($"<p class=\"bezahlt\">Diese Rechnung wurde am {Esc(Date(po))} vollständig bezahlt. Vielen Dank.</p>");
        }
        else if (!m.IsDraft && !m.IsCancelled)
        {
            sb.Append("<p>")
              .Append(m.DueOn is { } du
                  ? $"Bitte überweisen Sie den Gesamtbetrag von {Esc(FormatEuro(gross))} bis zum {Esc(Date(du))}"
                  : $"Bitte überweisen Sie den Gesamtbetrag von {Esc(FormatEuro(gross))}");
            var bank = new[]
            {
                m.Bank?.BankName is { } bn ? "Bank: " + bn : null,
                m.Bank?.Iban is { } ib ? "IBAN: " + ib : null,
                m.Bank?.Bic is { } bc ? "BIC: " + bc : null,
            }.Where(x => x is not null).Select(x => Esc(x!)).ToArray();
            sb.Append(bank.Length > 0 ? " auf folgendes Konto:</p>" : ".</p>");
            if (bank.Length > 0)
                sb.Append("<p class=\"konto\">").Append(string.Join("<br>", bank)).Append("</p>");
        }
        sb.Append("</div>");

        // ---- Notiz ----
        if (!string.IsNullOrWhiteSpace(m.Notes))
            sb.Append($"<div class=\"notiz\"><strong>Hinweis</strong><p>{Esc(m.Notes!)}</p></div>");

        // ---- Fußzeile: Steuer-Identität (falls gesetzt) + Marketing ----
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

    private static void Line(StringBuilder sb, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            sb.Append($"<div class=\"absender-zeile\">{Esc(value)}</div>");
    }

    private static string? CityLine(string? plz, string? city)
    {
        var s = string.Join(" ", new[] { plz, city }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return s.Length == 0 ? null : s;
    }

    private static string Date(DateOnly d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    internal static string GermanQuantity(decimal q)
        => q.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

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
        .stempel { position: fixed; top: 40mm; left: 0; right: 0; text-align: center;
                   font-size: 60pt; font-weight: 800; letter-spacing: 6pt;
                   color: rgba(194,59,46,0.10); transform: rotate(-24deg); z-index: 0; }
        .stempel.storno { color: rgba(194,59,46,0.16); }
        .kopf { display: flex; justify-content: space-between; align-items: flex-start; }
        .orgname { font-size: 14pt; font-weight: 700; }
        .absender-zeile { font-size: 9pt; color: #5b6672; margin-top: 0.5mm; }
        .doktitel { text-align: right; }
        h1 { font-size: 16pt; margin: 0; }
        .nr { color: #5b6672; }
        table { width: 100%; border-collapse: collapse; }
        .meta { margin-top: 8mm; }
        .meta th { text-align: left; width: 32mm; padding: 1mm 2mm 1mm 0; color: #5b6672;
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
        .zahlung { margin-top: 8mm; font-size: 10pt; break-inside: avoid; }
        .zahlung .konto { margin: 1mm 0 0; color: #1c2126; }
        .zahlung .bezahlt { color: #2e8b46; font-weight: 600; }
        .notiz { margin-top: 6mm; border: 1px solid #e3e7ea; border-radius: 2mm;
                 padding: 3mm; break-inside: avoid; }
        .notiz p { margin: 1mm 0 0; white-space: pre-wrap; }
        footer { position: fixed; bottom: -16mm; left: 0; right: 0; font-size: 7.5pt;
                 color: #98a2ac; border-top: 1px solid #e3e7ea; padding-top: 1mm; }
        """;
}
