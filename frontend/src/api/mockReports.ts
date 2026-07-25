// D4 (ADR-0065) — Auswertungs-Mock (Demo). Aggregiert aus den Mock-Listen (Rechnungen,
// Angebote, Mängel). Erledigte Wartungen zählt der Mock nicht mit (im Demo nicht getrackt) → 0;
// im Real-Modus liefert der Server die echte Zahl.
import type {
  DefectRow, InvoiceListRow, QuoteListRow, ReportsApi, YearlyReport,
} from './types'

export function createMockReports(deps: {
  listInvoices: () => Promise<InvoiceListRow[]>
  listQuotes: () => Promise<QuoteListRow[]>
  listDefects: () => Promise<DefectRow[]>
}): ReportsApi {
  return {
    async yearly(year) {
      const today = new Date().toISOString().slice(0, 10)
      const yStr = String(year)
      const [invoices, quotes, defects] = await Promise.all([
        deps.listInvoices(), deps.listQuotes(), deps.listDefects(),
      ])

      let revenuePaidCents = 0
      const revenueByMonthCents = Array<number>(12).fill(0)
      let openInvoicesCents = 0, openInvoicesCount = 0, overdueInvoicesCents = 0, overdueInvoicesCount = 0
      for (const inv of invoices) {
        if (inv.status === 'paid' && inv.paidOn?.slice(0, 4) === yStr) {
          revenuePaidCents += inv.grossCents
          revenueByMonthCents[Number(inv.paidOn.slice(5, 7)) - 1] += inv.grossCents
        } else if (inv.status === 'issued') {
          openInvoicesCents += inv.grossCents; openInvoicesCount++
          if (inv.dueOn && inv.dueOn < today) { overdueInvoicesCents += inv.grossCents; overdueInvoicesCount++ }
        }
      }

      let quotesTotal = 0, quotesAccepted = 0, quotesRejected = 0, quotesOpen = 0, openQuoteVolumeCents = 0
      for (const q of quotes) {
        if (q.createdAt.slice(0, 4) === yStr) {
          quotesTotal++
          if (q.status === 'accepted') quotesAccepted++
          else if (q.status === 'rejected') quotesRejected++
          else quotesOpen++
        }
        if (q.status === 'sent') openQuoteVolumeCents += q.grossCents
      }

      const openDefects = defects.filter((d: DefectRow) => d.status === 'open').length

      return {
        year, revenuePaidCents, revenueByMonthCents,
        openInvoicesCents, openInvoicesCount, overdueInvoicesCents, overdueInvoicesCount,
        quotesTotal, quotesAccepted, quotesRejected, quotesOpen, openQuoteVolumeCents,
        protocolsCompleted: 0, openDefects,
      } satisfies YearlyReport
    },
  }
}
