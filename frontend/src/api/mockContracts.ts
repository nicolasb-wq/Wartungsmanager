// ADR-0076 — Wartungsverträge-Mock (Demo). In-Memory; Lebenszyklus Entwurf → Aktiv → Gekündigt und
// „jetzt abrechnen" (rückt den nächsten Termin weiter). Im Real-Modus liefert der Server die echte
// Abrechnung (Rechnungserzeugung); der Mock demonstriert nur den Vertrags-Lebenszyklus.
import { ApiError } from './http/client'
import type {
  BillingInterval, ContractDetail, ContractInput, ContractListRow, ContractsApi,
  ContractRevenueSummary, ContractAssetRow,
} from './types'

/** Demo-Anlage des Kunden (P7) — schlanke Sicht für die Abdeckung. */
export interface MockCustomerAsset {
  assetId: string
  label: string
  propertyLabel: string
  defaultIntervalMonths: number
}

const isoDate = (d: Date) => d.toISOString().slice(0, 10)
const addMonths = (iso: string, months: number) => {
  const d = new Date(iso + 'T00:00:00Z')
  const day = d.getUTCDate()
  // Driftfrei wie ContractMath.NextInvoiceAfter (F1): erst auf den 1. klemmen, damit setUTCMonth
  // bei Monatsende NICHT überläuft (Jan 31 + 1 Monat wäre sonst „Feb 31" ⇒ JS rollt auf den
  // 3. März statt Feb 28), dann auf den Zieltag bzw. das Monatsende des Zielmonats klemmen.
  d.setUTCDate(1)
  d.setUTCMonth(d.getUTCMonth() + months)
  const lastDayOfTargetMonth = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + 1, 0)).getUTCDate()
  d.setUTCDate(Math.min(day, lastDayOfTargetMonth))
  return isoDate(d)
}
const intervalMonths = (i: BillingInterval) => (i === 'monthly' ? 1 : i === 'quarterly' ? 3 : 12)
// Driftfreier nächster Termin, am Vertragsbeginn verankert (Parität zu ContractMath.NextInvoiceAfter, F1).
const periodsElapsed = (start: string, periodStart: string, im: number) => {
  const s = new Date(start + 'T00:00:00Z'), p = new Date(periodStart + 'T00:00:00Z')
  return Math.floor(((p.getUTCFullYear() - s.getUTCFullYear()) * 12 + (p.getUTCMonth() - s.getUTCMonth())) / im)
}
const nextInvoiceAfter = (start: string, periodStart: string, i: BillingInterval) => {
  const im = intervalMonths(i)
  return addMonths(start, (periodsElapsed(start, periodStart, im) + 1) * im)
}
// Preis gilt je Intervall ⇒ auf ein Jahr normiert: monatlich ×12, quartalsweise ×4, jährlich ×1.
const annualizedCents = (priceCents: number, i: BillingInterval) =>
  priceCents * (i === 'monthly' ? 12 : i === 'quarterly' ? 4 : 1)

interface Stored extends ContractDetail {}

export function createMockContracts(deps: {
  customerName: (id: string) => Promise<string>
  taxSettings: () => Promise<{ taxRatePercent: number; smallBusiness: boolean }>
  customerAssets?: (customerId: string) => Promise<MockCustomerAsset[]>
}): ContractsApi {
  const contracts: Stored[] = []
  let counter = 1
  const coverage = new Map<string, Set<string>>()   // contractId → abgedeckte assetIds (P7)
  const planned = new Set<string>()                   // assetIds mit „aktivem Plan" (Demo)

  const listRow = (c: Stored): ContractListRow => ({
    id: c.id, number: c.number, customerName: c.customerName, status: c.status, title: c.title,
    priceCents: c.priceCents, billingInterval: c.billingInterval, startOn: c.startOn, endOn: c.endOn,
    nextInvoiceOn: c.nextInvoiceOn, createdAt: c.createdAt,
  })

  const apply = (c: Stored, input: ContractInput) => {
    c.title = input.title.trim()
    c.notes = input.notes?.trim() || null
    c.termMonths = input.termMonths
    c.priceCents = input.priceCents
    c.discountPercent = input.discountPercent
    c.effectivePriceCents = input.priceCents - Math.round((input.priceCents * input.discountPercent) / 100)
    c.priceIndexPercent = input.priceIndexPercent
    c.billingInterval = input.billingInterval
    c.autoRenew = input.autoRenew
    c.renewTermMonths = input.renewTermMonths ?? null
    c.noticePeriodDays = input.noticePeriodDays
  }

  return {
    async list(page, pageSize = 20) {
      const sorted = [...contracts].sort((a, b) => b.createdAt.localeCompare(a.createdAt))
      const start = (page - 1) * pageSize
      return { items: sorted.slice(start, start + pageSize).map(listRow), page, pageSize, total: contracts.length }
    },

    async get(id) {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      return { ...c }
    },

    async create(input) {
      if (!input.customerId) throw new ApiError(422, 'Bitte einen Kunden wählen.')
      const tax = await deps.taxSettings()
      const c: Stored = {
        id: crypto.randomUUID(), number: null, customerId: input.customerId,
        customerName: await deps.customerName(input.customerId), status: 'draft',
        title: '', notes: null, termMonths: 12, startOn: null, endOn: null, priceCents: 0,
        discountPercent: 0, effectivePriceCents: 0, priceIndexPercent: 0,
        billingInterval: 'yearly', taxRatePercent: tax.taxRatePercent, smallBusiness: tax.smallBusiness,
        autoRenew: false, renewTermMonths: null, noticePeriodDays: 90, nextInvoiceOn: null,
        lastInvoicedOn: null, cancelledOn: null, cancelNote: null, createdAt: new Date().toISOString(),
      }
      apply(c, input)
      contracts.push(c)
      return { ...c }
    },

    async update(id, input) {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      if (c.status !== 'draft') throw new ApiError(409, 'Nur ein Vertrag im Status Entwurf kann bearbeitet werden.')
      apply(c, input)
      return { ...c }
    },

    async activate(id, startOn) {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      if (c.status !== 'draft') throw new ApiError(422, 'Nur ein Entwurf kann aktiviert werden.')
      const start = startOn ?? isoDate(new Date())
      c.number = counter++
      c.startOn = start
      c.endOn = addMonths(start, c.termMonths)
      c.nextInvoiceOn = start
      c.status = 'active'
      return { ...c }
    },

    async cancel(id, note) {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      if (c.status !== 'draft' && c.status !== 'active')
        throw new ApiError(422, 'Dieser Vertrag kann nicht gekündigt werden.')
      c.status = 'cancelled'
      c.cancelledOn = isoDate(new Date())
      c.cancelNote = note?.trim() || null
      c.nextInvoiceOn = null
      return { ...c }
    },

    async billNow(id) {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      if (c.status !== 'active') throw new ApiError(422, 'Nur ein aktiver Vertrag kann abgerechnet werden.')
      if (!c.nextInvoiceOn) throw new ApiError(422, 'Für diesen Vertrag ist keine Abrechnung offen.')
      const periodStart = c.nextInvoiceOn
      c.lastInvoicedOn = periodStart
      // Driftfrei vom Vertragsbeginn ableiten (Review-Fix F1) — keine überzählige Schlussperiode.
      const next = nextInvoiceAfter(c.startOn ?? periodStart, periodStart, c.billingInterval)
      if (c.endOn && next >= c.endOn) {
        if (c.autoRenew) { c.endOn = addMonths(c.endOn, c.renewTermMonths ?? c.termMonths); c.nextInvoiceOn = next }
        else c.nextInvoiceOn = null
      } else c.nextInvoiceOn = next
      return { ...c }
    },

    // Demo: das echte PDF rendert der Server (Chromium). Im Mock ein Platzhalter-Blob.
    async downloadPdf(id) {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      const marke = c.status === 'draft' ? ' (ENTWURF)' : ''
      const text = `%PDF-1.4\n% Wartungsmanager Demo — Wartungsvertrag ${c.number === null ? '(Entwurf)' : 'Nr. ' + c.number}${marke}\n`
      return new Blob([text], { type: 'application/pdf' })
    },

    async assets(id): Promise<ContractAssetRow[]> {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      const all = (await deps.customerAssets?.(c.customerId)) ?? []
      const inSet = coverage.get(id) ?? new Set<string>()
      return all.map((a) => ({
        assetId: a.assetId, label: a.label, propertyLabel: a.propertyLabel,
        inContract: inSet.has(a.assetId), hasActivePlan: planned.has(a.assetId),
        defaultIntervalMonths: a.defaultIntervalMonths,
      }))
    },

    async setAssets(id, assetIds): Promise<ContractAssetRow[]> {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      const all = (await deps.customerAssets?.(c.customerId)) ?? []
      const valid = new Set(all.map((a) => a.assetId))
      if (assetIds.some((a) => !valid.has(a))) throw new ApiError(422, 'Eine Anlage gehört nicht zu diesem Kunden.')
      coverage.set(id, new Set(assetIds))
      return this.assets(id)
    },

    async generatePlans(id): Promise<{ created: number }> {
      const c = contracts.find((x) => x.id === id)
      if (!c) throw new ApiError(404, 'Wartungsvertrag nicht gefunden.')
      const inSet = coverage.get(id) ?? new Set<string>()
      let created = 0
      for (const aid of inSet) if (!planned.has(aid)) { planned.add(aid); created++ }
      return { created }
    },

    async summary(windowDays = 90): Promise<ContractRevenueSummary> {
      const active = contracts.filter((c) => c.status === 'active')
      const arrCents = active.reduce((s, c) => s + annualizedCents(c.effectivePriceCents, c.billingInterval), 0)
      const mrrCents = Math.round(arrCents / 12)
      const limit = addMonths(isoDate(new Date()), 0)   // heute
      const limitDate = new Date(limit + 'T00:00:00Z')
      limitDate.setUTCDate(limitDate.getUTCDate() + windowDays)
      const limitIso = isoDate(limitDate)
      const expiring = active
        .filter((c) => c.endOn !== null && c.endOn <= limitIso)
        .sort((a, b) => (a.endOn ?? '').localeCompare(b.endOn ?? ''))
        .map((c) => ({
          id: c.id, number: c.number, customerName: c.customerName, title: c.title,
          endOn: c.endOn as string, autoRenew: c.autoRenew, noticePeriodDays: c.noticePeriodDays,
        }))
      return { activeCount: active.length, mrrCents, arrCents, expiring }
    },
  }
}
