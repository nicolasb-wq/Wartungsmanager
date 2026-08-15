using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>
/// D4 (ADR-0065) — Jahres-Auswertung (Büro). Aggregiert über die vorhandenen Belege
/// (Rechnungen, Zahlungen, Angebote, Protokolle, Mängel) — KEIN eigenes Datenmodell. Jahres-
/// bezogene Zahlen (Umsatz, Angebots-Ausgang, erledigte Wartungen) filtern nach Datum;
/// „aktuelle" Zahlen (offene Posten, offenes Angebotsvolumen, offene Mängel) sind ein
/// Momentanwert, jahresunabhängig. Geld über <see cref="QuoteMath"/> (eine Rundungsquelle).
/// <b>Umsatz</b> ist seit ADR-0071 der tatsächliche Zahlungseingang (Zahlungen nach Zahldatum,
/// Teilzahlungen zählen anteilig); <b>offene Posten</b> sind Forderung (brutto + Mahngebühr) minus
/// bereits eingegangener Zahlungen — konsistent zur Offene-Posten-Liste.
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
            var today = Wm.Infrastructure.Common.WmTime.Today();

            // ---- Umsatz = tatsächlicher Zahlungseingang (ADR-0071), nach Zahldatum ----
            // Teilzahlungen zählen anteilig; unabhängig vom aktuellen Rechnungsstatus.
            // Perf (Totalprüfung): Zahlungen sind die am schnellsten wachsende Tabelle. Statt ALLE
            // Einzelzahlungen zu laden und im Speicher zu summieren, aggregiert PostgreSQL — Umsatz
            // je Monat des Jahres (12 Zeilen) und eingegangene Summe JE RECHNUNG (eine Zeile je
            // Rechnung, für die offenen Posten unten). Fachlich identisch, nur beschränkt geladen.
            var revenueByMonthRows = await ctx.InvoicePayments.AsNoTracking()
                .Where(p => p.PaidOn.Year == year)
                .GroupBy(p => p.PaidOn.Month)
                .Select(g => new { Month = g.Key, Cents = g.Sum(x => (long)x.AmountCents) })
                .ToListAsync(ct);
            long revenue = 0;
            var byMonth = new long[12];
            foreach (var r in revenueByMonthRows) { revenue += r.Cents; byMonth[r.Month - 1] = r.Cents; }

            var paidByInvoice = (await ctx.InvoicePayments.AsNoTracking()
                .GroupBy(p => p.InvoiceId)
                .Select(g => new { InvoiceId = g.Key, Cents = g.Sum(x => (long)x.AmountCents) })
                .ToListAsync(ct))
                .ToDictionary(x => x.InvoiceId, x => x.Cents);

            // ---- Offene Posten = Forderung (brutto + Mahngebühr) − eingegangene Zahlungen ----
            var invoices = await ctx.Invoices.AsNoTracking()
                .Where(i => i.Status == InvoiceStatus.Issued)
                .Select(i => new
                {
                    i.Id, i.TaxRatePercent, i.SmallBusiness, i.DueOn, i.ReminderFeeCents,
                    Lines = i.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                }).ToListAsync(ct);

            long openCents = 0, overdueCents = 0;
            int openCount = 0, overdueCount = 0;
            foreach (var inv in invoices)
            {
                var gross = Gross(inv.Lines.Select(l => (l.Quantity, l.UnitPriceCents)), inv.TaxRatePercent, inv.SmallBusiness);
                var open = InvoicePayments.OpenCents(gross + inv.ReminderFeeCents, paidByInvoice.GetValueOrDefault(inv.Id, 0));
                if (open <= 0) continue;
                openCents += open; openCount++;
                if (inv.DueOn is { } d && d < today) { overdueCents += open; overdueCount++; }
            }

            // ---- Angebote (im Jahr erstellt) ----
            // Jahres-Grenzen als UTC-Zeitpunkte des BERLINER Kalenderjahres (P-01): CreatedAt/
            // CompletedAt sind gespeicherte UTC-Instants. Am UTC-Jahr ausgerichtet (vorher
            // DateTimeOffset(..., TimeSpan.Zero)) zählte ein Beleg aus der ersten Nachtstunde des
            // 1.1. (Berlin) noch ins Vorjahr — inkonsistent zum Umsatz, der über das Berliner
            // Zahldatum (PaidOn) läuft. Eine Quelle: WmTime/WmZone.
            var yearStart = Wm.Infrastructure.Common.WmTime.YearStartUtc(year);
            var yearEnd = Wm.Infrastructure.Common.WmTime.YearStartUtc(year + 1);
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
