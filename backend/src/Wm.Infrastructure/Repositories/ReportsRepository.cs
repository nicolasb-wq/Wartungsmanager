using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>
/// D4 (ADR-0065) — Jahres-Auswertung (Büro). Aggregiert über die vorhandenen Belege
/// (Rechnungen, Angebote, Protokolle, Mängel) — KEIN eigenes Datenmodell. Jahres-
/// bezogene Zahlen (Umsatz, Angebots-Ausgang, erledigte Wartungen) filtern nach Datum;
/// „aktuelle" Zahlen (offene Posten, offenes Angebotsvolumen, offene Mängel) sind ein
/// Momentanwert, jahresunabhängig. Geld über <see cref="QuoteMath"/> (eine Rundungsquelle).
/// </summary>
public sealed record YearlyReport(
    int Year,
    // Umsatz (bezahlte Rechnungen, nach Zahldatum im Jahr)
    long RevenuePaidCents, IReadOnlyList<long> RevenueByMonthCents,
    // Offene Posten (aktueller Momentanwert)
    long OpenInvoicesCents, int OpenInvoicesCount, long OverdueInvoicesCents, int OverdueInvoicesCount,
    // Angebote (im Jahr erstellt) + aktuelles offenes Volumen
    int QuotesTotal, int QuotesAccepted, int QuotesRejected, int QuotesOpen, long OpenQuoteVolumeCents,
    // Wartungen & Mängel
    int ProtocolsCompleted, int OpenDefects);

public sealed class ReportsRepository(WmDbContext ctx)
{
    public Task<YearlyReport> YearlyAsync(int year, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            // ---- Rechnungen (mit Positionen) einmal laden, in C# aggregieren ----
            var invoices = await ctx.Invoices.AsNoTracking()
                .Select(i => new
                {
                    i.Status, i.TaxRatePercent, i.SmallBusiness, i.PaidOn, i.DueOn,
                    Lines = i.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                }).ToListAsync(ct);

            long revenue = 0;
            var byMonth = new long[12];
            long openCents = 0, overdueCents = 0;
            int openCount = 0, overdueCount = 0;
            foreach (var inv in invoices)
            {
                var gross = Gross(inv.Lines.Select(l => (l.Quantity, l.UnitPriceCents)), inv.TaxRatePercent, inv.SmallBusiness);
                if (inv.Status == InvoiceStatus.Paid && inv.PaidOn is { } po && po.Year == year)
                {
                    revenue += gross;
                    byMonth[po.Month - 1] += gross;
                }
                else if (inv.Status == InvoiceStatus.Issued)
                {
                    openCents += gross; openCount++;
                    if (inv.DueOn is { } d && d < today) { overdueCents += gross; overdueCount++; }
                }
            }

            // ---- Angebote (im Jahr erstellt) ----
            var yearStart = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var yearEnd = yearStart.AddYears(1);
            var quotes = await ctx.Quotes.AsNoTracking()
                .Select(q => new
                {
                    q.Status, q.TaxRatePercent, q.SmallBusiness, q.CreatedAt,
                    Lines = q.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                }).ToListAsync(ct);

            int qTotal = 0, qAccepted = 0, qRejected = 0, qOpen = 0;
            long openQuoteVolume = 0;
            foreach (var q in quotes)
            {
                if (q.CreatedAt >= yearStart && q.CreatedAt < yearEnd)
                {
                    qTotal++;
                    if (q.Status == QuoteStatus.Accepted) qAccepted++;
                    else if (q.Status == QuoteStatus.Rejected) qRejected++;
                    else qOpen++;   // draft + sent
                }
                // Aktuelles offenes Volumen: versendete, noch nicht entschiedene Angebote.
                if (q.Status == QuoteStatus.Sent)
                    openQuoteVolume += Gross(q.Lines.Select(l => (l.Quantity, l.UnitPriceCents)), q.TaxRatePercent, q.SmallBusiness);
            }

            // ---- Wartungen & Mängel ----
            var protocolsCompleted = await ctx.Protocols.AsNoTracking()
                .CountAsync(p => p.Status == ProtocolStatus.Completed
                    && p.CompletedAt >= yearStart && p.CompletedAt < yearEnd, ct);
            var openDefects = await ctx.Defects.AsNoTracking()
                .CountAsync(d => d.Status == DefectStatus.Open, ct);

            return new YearlyReport(year,
                revenue, byMonth,
                openCents, openCount, overdueCents, overdueCount,
                qTotal, qAccepted, qRejected, qOpen, openQuoteVolume,
                protocolsCompleted, openDefects);
        }, ct);

    private static long Gross(IEnumerable<(decimal Quantity, int UnitPriceCents)> lines, int taxRate, bool small)
    {
        var sub = QuoteMath.SubtotalCents(lines);
        return QuoteMath.GrossCents(sub, taxRate, small);
    }
}
