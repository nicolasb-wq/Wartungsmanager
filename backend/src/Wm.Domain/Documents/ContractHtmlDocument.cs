using System.Globalization;
using System.Text;

namespace Wm.Domain.Documents;

/// <summary>
/// ADR-0076 (P5) — HTML-Vorlage eines Wartungsvertrags; wird von headless Chromium
/// (ContractPdfService) zu PDF gedruckt. Wie die anderen Belege: alle Nutzertexte HTML-escaped,
/// selbstständig (keine externen Ressourcen), A4. Zeigt Absender/Betrieb, Kunde und die Konditionen
/// (Laufzeit, Preis/Intervall, Verlängerung, Kündigungsfrist). Entwürfe tragen den Vermerk ENTWURF.
/// </summary>
public static class ContractHtmlDocument
{
    public sealed record Sender(
        string? Street, string? PostalCode, string? City,
        string? Phone, string? Email, string? VatId, string? TaxNumber);

    public sealed record Model(
        string OrgName, int? Number, bool IsDraft, string StatusLabel,
        DateOnly CreatedOn, string CustomerName, string? CustomerAddress,
        string Title, string? Notes,
        int TermMonths, DateOnly? StartOn, DateOnly? EndOn,
        long PriceCents, int DiscountPercent, string IntervalLabel, int TaxRatePercent, bool SmallBusiness,
        bool AutoRenew, int? RenewTermMonths, int NoticePeriodDays, DateOnly? NextInvoiceOn,
        int PriceIndexPercent = 0, Sender? Sender = null);

    public static string Render(Model m)
    {
        var sb = new StringBuilder(6 * 1024);
        sb.Append("<!DOCTYPE html><html lang=\"de\"><head><meta charset=\"utf-8\">");
        sb.Append("<title>Wartungsvertrag</title><style>").Append(Css).Append("</style></head><body>");

        if (m.IsDraft) sb.Append("<div class=\"stempel\">ENTWURF</div>");

        // Kopf: Betrieb + Titel.
        sb.Append("<header class=\"kopf\"><div class=\"absender\">");
        sb.Append($"<div class=\"orgname\">{Esc(m.OrgName)}</div>");
        if (m.Sender is { } s)
        {
            Line(sb, s.Street);
            Line(sb, CityLine(s.PostalCode, s.City));
            Line(sb, s.Phone is null ? null : "Tel. " + s.Phone);
            Line(sb, s.Email);
        }
        sb.Append("</div><div class=\"doktitel\"><h1>Wartungsvertrag</h1><div class=\"nr\">")
          .Append(m.Number is { } n ? "Nr. " + n : "(Entwurf)").Append("</div></div></header>");

        // Meta.
        sb.Append("<table class=\"meta\"><tbody>");
        MetaRow(sb, "Kunde", m.CustomerName + (m.CustomerAddress is null ? "" : ", " + m.CustomerAddress));
        MetaRow(sb, "Datum", Date(m.CreatedOn));
        MetaRow(sb, "Status", m.StatusLabel);
        MetaRow(sb, "Leistung", m.Title);
        sb.Append("</tbody></table>");

        // Konditionen.
        sb.Append("<h2>Vertragskonditionen</h2><table class=\"kond\"><tbody>");
        MetaRow(sb, "Laufzeit", TermLabel(m.TermMonths));
        MetaRow(sb, "Beginn", m.StartOn is { } b ? Date(b) : "—");
        MetaRow(sb, "Ende", m.EndOn is { } e ? Date(e) : "—");
        var preis = FormatEuro(m.PriceCents) + " " + (m.SmallBusiness ? "(inkl., §19 UStG)" : $"zzgl. {m.TaxRatePercent} % MwSt")
            + " / " + m.IntervalLabel;
        MetaRow(sb, "Preis", preis);
        if (m.DiscountPercent > 0)
        {
            var eff = m.PriceCents - (m.PriceCents * m.DiscountPercent + 50) / 100;
            MetaRow(sb, "Rabatt", $"{m.DiscountPercent} % — effektiv {FormatEuro(eff)} / {m.IntervalLabel}");
        }
        MetaRow(sb, "Automatische Verlängerung", m.AutoRenew
            ? "ja" + (m.RenewTermMonths is { } r ? $" (um {TermLabel(r)})" : "")
            : "nein");
        if (m.PriceIndexPercent > 0)
            MetaRow(sb, "Preisanpassung", $"+{m.PriceIndexPercent} % je Verlängerung");
        MetaRow(sb, "Kündigungsfrist", $"{m.NoticePeriodDays} Tage");
        if (m.NextInvoiceOn is { } ni) MetaRow(sb, "Nächste Abrechnung", Date(ni));
        sb.Append("</tbody></table>");

        if (!string.IsNullOrWhiteSpace(m.Notes))
            sb.Append($"<div class=\"notiz\"><strong>Hinweis</strong><p>{Esc(m.Notes!)}</p></div>");

        // Unterschriften.
        sb.Append("<div class=\"sign\"><div><div class=\"linie\"></div>Ort, Datum — Auftraggeber</div>")
          .Append("<div><div class=\"linie\"></div>Ort, Datum — Auftragnehmer</div></div>");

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

    /// <summary>„2 Jahre 6 Monate" / „1 Jahr" / „6 Monate" aus Monaten.</summary>
    internal static string TermLabel(int months)
    {
        var y = months / 12;
        var mo = months % 12;
        var parts = new List<string>(2);
        if (y > 0) parts.Add($"{y} {(y == 1 ? "Jahr" : "Jahre")}");
        if (mo > 0) parts.Add($"{mo} {(mo == 1 ? "Monat" : "Monate")}");
        return parts.Count == 0 ? "0 Monate" : string.Join(" ", parts);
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

    internal static string FormatEuro(long cents)
    {
        long abs = Math.Abs(cents);
        var digits = (abs / 100).ToString(CultureInfo.InvariantCulture);
        var grouped = new StringBuilder(digits.Length + digits.Length / 3);
        for (int i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % 3 == 0) grouped.Append('.');
            grouped.Append(digits[i]);
        }
        return (cents < 0 ? "-" : "") + grouped + "," + ((int)(abs % 100)).ToString("00", CultureInfo.InvariantCulture) + " €";
    }

    internal static string Esc(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            sb.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\'' => "&#39;", _ => c.ToString() });
        return sb.ToString();
    }

    private static void MetaRow(StringBuilder sb, string label, string value)
        => sb.Append($"<tr><th>{Esc(label)}</th><td>{Esc(value)}</td></tr>");

    private const string Css = """
        @page { size: A4; margin: 18mm 16mm 24mm 16mm; }
        * { box-sizing: border-box; }
        body { font-family: system-ui, 'Segoe UI', Arial, sans-serif; font-size: 10.5pt; color: #1c2126; margin: 0; }
        .stempel { position: fixed; top: 40mm; left: 0; right: 0; text-align: center; font-size: 60pt;
                   font-weight: 800; letter-spacing: 6pt; color: rgba(200,200,200,.35); transform: rotate(-18deg); }
        .kopf { display: flex; justify-content: space-between; align-items: flex-start; margin-bottom: 10mm; }
        .orgname { font-weight: 700; font-size: 12pt; }
        .absender-zeile { color: #55606a; font-size: 9pt; }
        .doktitel { text-align: right; }
        .doktitel h1 { margin: 0; font-size: 20pt; }
        .doktitel .nr { color: #55606a; }
        h2 { font-size: 11pt; margin: 8mm 0 2mm; }
        table.meta, table.kond { width: 100%; border-collapse: collapse; }
        table.meta th, table.kond th { text-align: left; width: 42mm; color: #55606a; font-weight: 600;
                                       vertical-align: top; padding: 1.5mm 0; }
        table.meta td, table.kond td { padding: 1.5mm 0; }
        table.kond tr { border-bottom: 1px solid #eceff2; }
        .notiz { margin-top: 6mm; padding: 3mm; background: #f6f8fa; border-radius: 2mm; }
        .notiz p { margin: 1mm 0 0; }
        .sign { display: flex; gap: 12mm; margin-top: 16mm; font-size: 9pt; color: #55606a; }
        .sign > div { flex: 1; }
        .linie { border-top: 1px solid #1c2126; margin-bottom: 1.5mm; height: 10mm; }
        footer { position: fixed; bottom: 10mm; left: 16mm; right: 16mm; text-align: center;
                 color: #8a949d; font-size: 8pt; border-top: 1px solid #eceff2; padding-top: 2mm; }
        """;
}
