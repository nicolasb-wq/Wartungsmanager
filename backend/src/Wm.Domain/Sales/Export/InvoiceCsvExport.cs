using System.Globalization;
using Wm.Domain.Crm.Export;

namespace Wm.Domain.Sales.Export;

/// <summary>Eine Export-Zeile je Rechnung (fertig gerechnet) für die Buchhaltung/den Steuerberater.
/// Geld in Cent; die Darstellung übernimmt <see cref="InvoiceCsvExport"/> (deutsches Format).</summary>
public sealed record InvoiceExportRow(
    int? Number, DateOnly? IssuedOn, DateOnly? DueOn, string CustomerName,
    long NetCents, long TaxCents, long GrossCents, long ReminderFeeCents,
    long PaidCents, long OpenCents, DateOnly? PaidOn, string Status);

/// <summary>
/// Buchhaltungs-Export der Rechnungen als CSV — dieselbe gehärtete Mechanik wie der Kunden-Export
/// (<see cref="CsvExport"/>: UTF-8-BOM, Semikolon/CRLF, RFC-4180-Quoting, Formel-Injection-Schutz,
/// Streaming). Beträge im deutschen Format (Komma, zwei Nachkommastellen), Datum <c>tt.MM.jjjj</c>.
/// Bewusst OHNE Entwürfe (keine Nummer, kein Beleg).
/// </summary>
public static class InvoiceCsvExport
{
    public static readonly string[] Header =
    [
        "Rechnungsnr.", "Rechnungsdatum", "Fällig am", "Kunde",
        "Netto", "MwSt", "Brutto", "Mahngebühr", "Bezahlt", "Offen", "Bezahlt am", "Status",
    ];

    public static IEnumerable<string> Render(IEnumerable<InvoiceExportRow> rows)
        => CsvExport.Render(Header, rows.Select(r => new string?[]
        {
            r.Number?.ToString(CultureInfo.InvariantCulture),
            Date(r.IssuedOn), Date(r.DueOn), r.CustomerName,
            Euro(r.NetCents), Euro(r.TaxCents), Euro(r.GrossCents), Euro(r.ReminderFeeCents),
            Euro(r.PaidCents), Euro(r.OpenCents), Date(r.PaidOn), StatusLabel(r.Status),
        }));

    /// <summary>Cent → „476,00" (deutsches Dezimalkomma, zwei Nachkommastellen).</summary>
    internal static string Euro(long cents)
        => (cents / 100m).ToString("0.00", CultureInfo.GetCultureInfo("de-DE"));

    private static string Date(DateOnly? d)
        => d?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string StatusLabel(string status) => status switch
    {
        "issued" => "Gestellt",
        "paid" => "Bezahlt",
        "cancelled" => "Storniert",
        "draft" => "Entwurf",
        _ => status,
    };
}
