// D1 (ADR-0060) — Angebote-Mock (Demo). In-Memory; „aus Mängeln" nutzt den Mangel-Mock
// (Kunde ableiten, Mängel → „angeboten"). Summen über dieselbe money-Logik wie die UI.
import { ApiError } from './http/client'
import { grossCents, lineCents, subtotalCents, taxCents } from '../lib/money'
import type {
  DefectRow, DefectStatus, QuoteDetail, QuoteListRow, QuoteStatus, QuotesApi,
} from './types'

interface StoredLine {
  id: string; position: number; description: string; quantity: number
  unitPriceCents: number; sourceDefectId: string | null
}
interface StoredQuote {
  id: string; number: number; customerId: string; customerName: string; status: QuoteStatus
  taxRatePercent: number; smallBusiness: boolean; title: string | null; notes: string | null
  createdAt: string; lines: StoredLine[]
}

const ALLOWED: Record<QuoteStatus, QuoteStatus[]> = {
  draft: ['sent'], sent: ['accepted', 'rejected', 'draft'], accepted: [], rejected: ['draft'],
}

export function createMockQuotes(deps: {
  listDefects: () => Promise<DefectRow[]>
  setDefectStatus: (id: string, status: DefectStatus) => Promise<void>
  taxSettings: () => Promise<{ taxRatePercent: number; smallBusiness: boolean }>
}): QuotesApi {
  const quotes: StoredQuote[] = []
  let counter = 1

  const detail = (q: StoredQuote): QuoteDetail => {
    const sub = subtotalCents(q.lines)
    return {
      id: q.id, number: q.number, customerId: q.customerId, customerName: q.customerName,
      customerEmail: null,
      status: q.status, taxRatePercent: q.taxRatePercent, smallBusiness: q.smallBusiness,
      title: q.title, notes: q.notes, createdAt: q.createdAt,
      lines: q.lines.map((l) => ({
        id: l.id, position: l.position, description: l.description, quantity: l.quantity,
        unitPriceCents: l.unitPriceCents, lineCents: lineCents(l.quantity, l.unitPriceCents),
        sourceDefectId: l.sourceDefectId,
      })),
      subtotalCents: sub, taxCents: taxCents(sub, q.taxRatePercent, q.smallBusiness),
      grossCents: grossCents(sub, q.taxRatePercent, q.smallBusiness),
    }
  }

  return {
    async list(page, pageSize = 20) {
      const sorted = [...quotes].sort((a, b) => b.createdAt.localeCompare(a.createdAt))
      const start = (page - 1) * pageSize
      const items: QuoteListRow[] = sorted.slice(start, start + pageSize).map((q) => {
        const sub = subtotalCents(q.lines)
        return {
          id: q.id, number: q.number, customerName: q.customerName, status: q.status,
          grossCents: grossCents(sub, q.taxRatePercent, q.smallBusiness), createdAt: q.createdAt,
        }
      })
      return { items, page, pageSize, total: quotes.length }
    },

    async get(id) {
      const q = quotes.find((x) => x.id === id)
      if (!q) throw new ApiError(404, 'Angebot nicht gefunden.')
      return detail(q)
    },

    async create(input) {
      const tax = await deps.taxSettings()
      let customerName = 'Kunde'
      const customerId = input.customerId ?? crypto.randomUUID()
      const lines: StoredLine[] = []
      const defectIds = input.defectIds ?? []

      if (defectIds.length) {
        const chosen = (await deps.listDefects()).filter((d) => defectIds.includes(d.id))
        if (chosen.length !== new Set(defectIds).size) throw new ApiError(404, 'Mangel nicht gefunden.')
        if (chosen.some((d) => d.status !== 'open')) throw new ApiError(422, 'Nur offene Mängel.')
        if (new Set(chosen.map((d) => d.customerName)).size !== 1)
          throw new ApiError(422, 'Mängel gehören zu verschiedenen Kunden.')
        customerName = chosen[0].customerName
        chosen.forEach((d, i) => lines.push({
          id: crypto.randomUUID(), position: i + 1, description: d.description,
          quantity: 1, unitPriceCents: 0, sourceDefectId: d.id,
        }))
        for (const d of chosen) await deps.setDefectStatus(d.id, 'quoted')
      } else if (!input.customerId) {
        throw new ApiError(422, 'Bitte einen Kunden wählen oder Mängel übernehmen.')
      }

      const q: StoredQuote = {
        id: crypto.randomUUID(), number: counter++, customerId, customerName, status: 'draft',
        taxRatePercent: tax.taxRatePercent, smallBusiness: tax.smallBusiness,
        title: input.title?.trim() || null, notes: null, createdAt: new Date().toISOString(), lines,
      }
      quotes.push(q)
      return detail(q)
    },

    async update(id, input) {
      const q = quotes.find((x) => x.id === id)
      if (!q) throw new ApiError(404, 'Angebot nicht gefunden.')
      if (q.status !== 'draft') throw new ApiError(409, 'Nur Angebote im Status Entwurf sind bearbeitbar.')
      q.title = input.title?.trim() || null
      q.notes = input.notes?.trim() || null
      q.lines = input.lines.map((l, i) => ({
        id: crypto.randomUUID(), position: i + 1, description: l.description.trim(),
        quantity: l.quantity, unitPriceCents: l.unitPriceCents, sourceDefectId: null,
      }))
      return detail(q)
    },

    async setStatus(id, status) {
      const q = quotes.find((x) => x.id === id)
      if (!q) throw new ApiError(404, 'Angebot nicht gefunden.')
      if (q.status !== status && !ALLOWED[q.status].includes(status))
        throw new ApiError(422, 'Dieser Statuswechsel ist nicht erlaubt.')
      q.status = status
      return detail(q)
    },

    // Demo: das echte PDF rendert der Server (Chromium). Im Mock genügt ein
    // Platzhalter-Blob, damit der Download-Knopf auch in der Vorführung reagiert.
    async downloadPdf(id) {
      const q = quotes.find((x) => x.id === id)
      if (!q) throw new ApiError(404, 'Angebot nicht gefunden.')
      const text = `%PDF-1.4\n% Wartungsmanager Demo — Angebot Nr. ${q.number}`
        + `${q.status === 'draft' ? ' (ENTWURF)' : ''}\n`
      return new Blob([text], { type: 'application/pdf' })
    },

    // A2: Im Demo/Mock kein echter Versand — bestätigt nur, wohin es ginge.
    async sendEmail(id, input) {
      const q = quotes.find((x) => x.id === id)
      if (!q) throw new ApiError(404, 'Angebot nicht gefunden.')
      const to = input.to?.trim()
      if (!to) throw new ApiError(422, 'Bitte eine E-Mail-Adresse angeben.')
      return { sentTo: to, testMode: false }
    },
  }
}
