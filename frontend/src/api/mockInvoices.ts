// D2 (ADR-0063) — Rechnungen-Mock (Demo). In-Memory; „aus Angebot" kopiert Positionen/MwSt
// aus dem Angebots-Mock, „frei" nutzt Kunde + Org-Vorgaben. Summen über dieselbe money-Logik.
import { ApiError } from './http/client'
import { grossCents, lineCents, subtotalCents, taxCents } from '../lib/money'
import { dunningFeeCents, nextDunningLevel, dunningStageLabel } from '../lib/dunning'
import type {
  InvoiceDetail, InvoiceListRow, InvoiceStatus, InvoicesApi, QuoteDetail,
} from './types'

// Mahnwesen-Mock: feste Beispiel-Mahngebühr je Stufe (Demo ohne Org-Einstellungen-Backend).
const MOCK_ORG_FEE_CENTS = 500

interface StoredLine {
  id: string; position: number; description: string; quantity: number; unitPriceCents: number
  sourceMaterialId: string | null
}
interface StoredInvoice {
  id: string; number: number | null; customerId: string; customerName: string; status: InvoiceStatus
  taxRatePercent: number; smallBusiness: boolean; paymentTermDays: number
  title: string | null; notes: string | null; sourceQuoteId: string | null
  issuedOn: string | null; dueOn: string | null; paidOn: string | null
  createdAt: string; lines: StoredLine[]
  reminderLevel: number; lastRemindedOn: string | null; reminderFeeCents: number
  payments: { id: string; amountCents: number; paidOn: string; note: string | null }[]
}

const ALLOWED: Record<InvoiceStatus, InvoiceStatus[]> = {
  draft: ['issued', 'cancelled'], issued: ['paid', 'cancelled'], paid: [], cancelled: [],
}

const isoDate = (d: Date) => d.toISOString().slice(0, 10)

export function createMockInvoices(deps: {
  getQuote: (id: string) => Promise<QuoteDetail>
  customerName: (id: string) => Promise<string>
  orgDefaults: () => Promise<{ taxRatePercent: number; smallBusiness: boolean; paymentTermDays: number }>
  consumeMaterial: (materialId: string, qty: number) => void
}): InvoicesApi {
  const invoices: StoredInvoice[] = []
  let counter = 1

  const detail = (inv: StoredInvoice): InvoiceDetail => {
    const sub = subtotalCents(inv.lines)
    const gross = grossCents(sub, inv.taxRatePercent, inv.smallBusiness)
    const total = gross + inv.reminderFeeCents
    const paid = inv.payments.reduce((s, p) => s + p.amountCents, 0)
    return {
      id: inv.id, number: inv.number, customerId: inv.customerId, customerName: inv.customerName,
      customerEmail: null,
      status: inv.status, taxRatePercent: inv.taxRatePercent, smallBusiness: inv.smallBusiness,
      paymentTermDays: inv.paymentTermDays, title: inv.title, notes: inv.notes,
      sourceQuoteId: inv.sourceQuoteId, issuedOn: inv.issuedOn, dueOn: inv.dueOn, paidOn: inv.paidOn,
      createdAt: inv.createdAt,
      lines: inv.lines.map((l) => ({
        id: l.id, position: l.position, description: l.description, quantity: l.quantity,
        unitPriceCents: l.unitPriceCents, lineCents: lineCents(l.quantity, l.unitPriceCents),
        sourceMaterialId: l.sourceMaterialId,
      })),
      subtotalCents: sub, taxCents: taxCents(sub, inv.taxRatePercent, inv.smallBusiness),
      grossCents: grossCents(sub, inv.taxRatePercent, inv.smallBusiness),
      reminderLevel: inv.reminderLevel, lastRemindedOn: inv.lastRemindedOn,
      reminderFeeCents: inv.reminderFeeCents, orgReminderFeeCents: MOCK_ORG_FEE_CENTS,
      paidCents: paid, openCents: Math.max(0, total - paid),
      payments: [...inv.payments].sort((a, b) => b.paidOn.localeCompare(a.paidOn)),
    }
  }

  return {
    async list(page, pageSize = 20) {
      const sorted = [...invoices].sort((a, b) => b.createdAt.localeCompare(a.createdAt))
      const start = (page - 1) * pageSize
      const items: InvoiceListRow[] = sorted.slice(start, start + pageSize).map((inv) => {
        const sub = subtotalCents(inv.lines)
        return {
          id: inv.id, number: inv.number, customerName: inv.customerName, status: inv.status,
          grossCents: grossCents(sub, inv.taxRatePercent, inv.smallBusiness),
          issuedOn: inv.issuedOn, dueOn: inv.dueOn, paidOn: inv.paidOn, createdAt: inv.createdAt,
        }
      })
      return { items, page, pageSize, total: invoices.length }
    },

    async get(id) {
      const inv = invoices.find((x) => x.id === id)
      if (!inv) throw new ApiError(404, 'Rechnung nicht gefunden.')
      return detail(inv)
    },

    async create(input) {
      const org = await deps.orgDefaults()
      const inv: StoredInvoice = {
        id: crypto.randomUUID(), number: null, customerId: '', customerName: 'Kunde', status: 'draft',
        taxRatePercent: org.taxRatePercent, smallBusiness: org.smallBusiness,
        paymentTermDays: org.paymentTermDays, title: input.title?.trim() || null, notes: null,
        sourceQuoteId: null, issuedOn: null, dueOn: null, paidOn: null,
        createdAt: new Date().toISOString(), lines: [],
        reminderLevel: 0, lastRemindedOn: null, reminderFeeCents: 0, payments: [],
      }

      if (input.sourceQuoteId) {
        const q = await deps.getQuote(input.sourceQuoteId)
        if (q.status !== 'accepted') throw new ApiError(422, 'Nur ein angenommenes Angebot kann übernommen werden.')
        if (invoices.some((x) => x.sourceQuoteId === q.id && x.status !== 'cancelled'))
          throw new ApiError(422, 'Zu diesem Angebot besteht bereits eine Rechnung.')
        inv.customerId = q.customerId
        inv.customerName = q.customerName
        inv.sourceQuoteId = q.id
        inv.taxRatePercent = q.taxRatePercent
        inv.smallBusiness = q.smallBusiness
        inv.title = inv.title ?? q.title
        inv.lines = q.lines.map((l, i) => ({
          id: crypto.randomUUID(), position: i + 1, description: l.description,
          quantity: l.quantity, unitPriceCents: l.unitPriceCents, sourceMaterialId: null,
        }))
      } else if (input.customerId) {
        inv.customerId = input.customerId
        inv.customerName = await deps.customerName(input.customerId)
      } else {
        throw new ApiError(422, 'Bitte einen Kunden wählen oder ein Angebot übernehmen.')
      }

      invoices.push(inv)
      return detail(inv)
    },

    async update(id, input) {
      const inv = invoices.find((x) => x.id === id)
      if (!inv) throw new ApiError(404, 'Rechnung nicht gefunden.')
      if (inv.status !== 'draft') throw new ApiError(409, 'Nur Rechnungen im Status Entwurf sind bearbeitbar.')
      inv.title = input.title?.trim() || null
      inv.notes = input.notes?.trim() || null
      inv.lines = input.lines.map((l, i) => ({
        id: crypto.randomUUID(), position: i + 1, description: l.description.trim(),
        quantity: l.quantity, unitPriceCents: l.unitPriceCents, sourceMaterialId: l.sourceMaterialId ?? null,
      }))
      return detail(inv)
    },

    async setStatus(id, status) {
      const inv = invoices.find((x) => x.id === id)
      if (!inv) throw new ApiError(404, 'Rechnung nicht gefunden.')
      if (inv.status !== status && !ALLOWED[inv.status].includes(status))
        throw new ApiError(422, 'Dieser Statuswechsel ist nicht erlaubt.')

      if (inv.status !== status && status === 'issued') {
        if (inv.lines.length === 0) throw new ApiError(422, 'Eine Rechnung ohne Positionen kann nicht gestellt werden.')
        inv.number = counter++
        const now = new Date()
        inv.issuedOn = isoDate(now)
        const due = new Date(now); due.setDate(due.getDate() + inv.paymentTermDays)
        inv.dueOn = isoDate(due)
        // D3b: Material-Positionen buchen einen Lager-Abgang.
        for (const l of inv.lines) if (l.sourceMaterialId) deps.consumeMaterial(l.sourceMaterialId, l.quantity)
      } else if (inv.status !== status && status === 'paid') {
        inv.paidOn = isoDate(new Date())
      }
      inv.status = status
      return detail(inv)
    },

    // Demo: das echte PDF rendert der Server (Chromium). Im Mock ein Platzhalter-Blob.
    async downloadPdf(id) {
      const inv = invoices.find((x) => x.id === id)
      if (!inv) throw new ApiError(404, 'Rechnung nicht gefunden.')
      const marke = inv.status === 'draft' ? ' (ENTWURF)' : inv.status === 'cancelled' ? ' (STORNIERT)' : ''
      const text = `%PDF-1.4\n% Wartungsmanager Demo — Rechnung ${inv.number === null ? '(Entwurf)' : '#' + inv.number}${marke}\n`
      return new Blob([text], { type: 'application/pdf' })
    },

    // A2: Im Demo/Mock kein echter Versand — bestätigt nur, wohin es ginge.
    async sendEmail(id, input) {
      const inv = invoices.find((x) => x.id === id)
      if (!inv) throw new ApiError(404, 'Rechnung nicht gefunden.')
      const to = input.to?.trim()
      if (!to) throw new ApiError(422, 'Bitte eine E-Mail-Adresse angeben.')
      return { sentTo: to, testMode: false }
    },

    // Mahnwesen: eskaliert die Stufe (nur bei gestellt + überfällig) und setzt die Mahngebühr.
    async sendReminder(id, input) {
      const inv = invoices.find((x) => x.id === id)
      if (!inv) throw new ApiError(404, 'Rechnung nicht gefunden.')
      if (inv.status !== 'issued') throw new ApiError(409, 'Nur eine gestellte Rechnung kann gemahnt werden.')
      if (!inv.dueOn || inv.dueOn >= isoDate(new Date()))
        throw new ApiError(409, 'Diese Rechnung ist noch nicht überfällig.')
      const to = input.to?.trim()
      if (!to) throw new ApiError(422, 'Bitte eine E-Mail-Adresse angeben.')

      const level = nextDunningLevel(inv.reminderLevel)
      const fee = dunningFeeCents(level, MOCK_ORG_FEE_CENTS)
      const sub = subtotalCents(inv.lines)
      const total = grossCents(sub, inv.taxRatePercent, inv.smallBusiness) + fee
      inv.reminderLevel = level
      inv.lastRemindedOn = isoDate(new Date())
      inv.reminderFeeCents = fee
      return { sentTo: to, testMode: false, level, stageLabel: dunningStageLabel(level), feeCents: fee, totalCents: total }
    },

    async openItems() {
      const heute = isoDate(new Date())
      const rows = invoices.filter((i) => i.status === 'issued').map((i) => {
        const gross = grossCents(subtotalCents(i.lines), i.taxRatePercent, i.smallBusiness)
        return {
          id: i.id, number: i.number, customerName: i.customerName,
          grossCents: gross, reminderFeeCents: i.reminderFeeCents, openCents: gross + i.reminderFeeCents,
          issuedOn: i.issuedOn, dueOn: i.dueOn, reminderLevel: i.reminderLevel, lastRemindedOn: i.lastRemindedOn,
        }
      }).sort((a, b) => (a.dueOn ?? '9999').localeCompare(b.dueOn ?? '9999')
        || (a.number ?? 1e9) - (b.number ?? 1e9))
      const overdue = rows.filter((r) => r.dueOn !== null && r.dueOn < heute)
      return {
        items: rows, count: rows.length,
        openTotalCents: rows.reduce((s, r) => s + r.openCents, 0),
        overdueCount: overdue.length,
        overdueOpenCents: overdue.reduce((s, r) => s + r.openCents, 0),
      }
    },

    async addPayment(id, input) {
      const inv = invoices.find((x) => x.id === id)
      if (!inv) throw new ApiError(404, 'Rechnung nicht gefunden.')
      if (inv.status === 'draft' || inv.status === 'cancelled')
        throw new ApiError(409, 'Zahlungen sind nur zu einer gestellten Rechnung möglich.')
      if (!(input.amountCents > 0)) throw new ApiError(422, 'Der Betrag muss größer als 0 sein.')
      inv.payments.push({
        id: crypto.randomUUID(), amountCents: input.amountCents,
        paidOn: input.paidOn ?? isoDate(new Date()), note: input.note?.trim() || null,
      })
      reconcile(inv)
      return detail(inv)
    },

    async deletePayment(id, paymentId) {
      const inv = invoices.find((x) => x.id === id)
      if (!inv) throw new ApiError(404, 'Rechnung nicht gefunden.')
      inv.payments = inv.payments.filter((p) => p.id !== paymentId)
      reconcile(inv)
      return detail(inv)
    },

    async exportCsv(year) {
      // Demo: echte Belege (keine Entwürfe), optional je Rechnungsjahr; deutsches Format.
      const euro = (c: number) => (c / 100).toFixed(2).replace('.', ',')
      const label = (s: InvoiceStatus) =>
        s === 'issued' ? 'Gestellt' : s === 'paid' ? 'Bezahlt' : s === 'cancelled' ? 'Storniert' : 'Entwurf'
      const header = 'Rechnungsnr.;Rechnungsdatum;Fällig am;Kunde;Netto;MwSt;Brutto;Mahngebühr;Bezahlt;Offen;Bezahlt am;Status'
      const rows = invoices
        .filter((i) => i.status !== 'draft' && (year == null || i.issuedOn?.slice(0, 4) === String(year)))
        .map((i) => {
          const net = subtotalCents(i.lines)
          const gross = grossCents(net, i.taxRatePercent, i.smallBusiness)
          const paid = i.payments.reduce((s, p) => s + p.amountCents, 0)
          const open = i.status === 'cancelled' ? 0 : Math.max(0, gross + i.reminderFeeCents - paid)
          const de = (iso: string | null) => (iso ? iso.split('-').reverse().join('.') : '')
          return [i.number ?? '', de(i.issuedOn), de(i.dueOn), i.customerName,
            euro(net), euro(taxCents(net, i.taxRatePercent, i.smallBusiness)), euro(gross),
            euro(i.reminderFeeCents), euro(paid), euro(open), de(i.paidOn), label(i.status)].join(';')
        })
      return new Blob(['﻿' + [header, ...rows].join('\r\n') + '\r\n'], { type: 'text/csv;charset=utf-8' })
    },

    async runReminders() {
      const heute = isoDate(new Date())
      const faellig = invoices.filter((i) => i.status === 'issued' && i.dueOn && i.dueOn < heute)
      for (const inv of faellig) {
        const level = nextDunningLevel(inv.reminderLevel)
        inv.reminderLevel = level
        inv.reminderFeeCents = dunningFeeCents(level, MOCK_ORG_FEE_CENTS)
        inv.lastRemindedOn = heute
      }
      return { total: faellig.length, sent: faellig.length, redirectedTestMode: 0, noRecipient: 0, failed: 0 }
    },

    async byCustomer(customerId) {
      const heute = isoDate(new Date())
      const items = invoices
        .filter((i) => i.customerId === customerId)
        .sort((a, b) => b.createdAt.localeCompare(a.createdAt))
        .map((i) => {
          const gross = grossCents(subtotalCents(i.lines), i.taxRatePercent, i.smallBusiness)
          const paid = i.payments.reduce((s, p) => s + p.amountCents, 0)
          const open = i.status === 'issued' ? Math.max(0, gross + i.reminderFeeCents - paid) : 0
          return {
            id: i.id, number: i.number, status: i.status, grossCents: gross, openCents: open,
            issuedOn: i.issuedOn, dueOn: i.dueOn, paidOn: i.paidOn, createdAt: i.createdAt,
          }
        })
      return {
        items,
        openTotalCents: items.reduce((s, r) => s + r.openCents, 0),
        overdueOpenCents: items.filter((r) => r.openCents > 0 && r.dueOn && r.dueOn < heute)
          .reduce((s, r) => s + r.openCents, 0),
      }
    },
  }

  // Auto-Status: volle Deckung ⇒ bezahlt (Zahldatum = spätestes), sonst zurück auf gestellt.
  function reconcile(inv: StoredInvoice) {
    if (inv.status === 'draft' || inv.status === 'cancelled') return
    const total = grossCents(subtotalCents(inv.lines), inv.taxRatePercent, inv.smallBusiness) + inv.reminderFeeCents
    const paid = inv.payments.reduce((s, p) => s + p.amountCents, 0)
    if (total > 0 && paid >= total) {
      inv.status = 'paid'
      inv.paidOn = inv.payments.reduce((m, p) => (p.paidOn > m ? p.paidOn : m), inv.payments[0].paidOn)
    } else if (inv.status === 'paid') {
      inv.status = 'issued'; inv.paidOn = null
    }
  }
}
