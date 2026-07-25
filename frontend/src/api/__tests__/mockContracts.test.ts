// ADR-0076: der Wartungsvertrags-Mock spiegelt den Backend-Lebenszyklus (Entwurf → Aktiv → Abrechnen
// → Gekündigt) inkl. Laufzeit/Termin-Mathematik.
import { describe, expect, it } from 'vitest'
import { createMockContracts } from '../mockContracts'
import type { ContractInput } from '../types'

function neu() {
  return createMockContracts({
    customerName: async () => 'Kunde',
    taxSettings: async () => ({ taxRatePercent: 19, smallBusiness: false }),
  })
}

const basis: ContractInput = {
  customerId: 'c1', title: 'Heizungswartung', termMonths: 24, priceCents: 30000,
  billingInterval: 'yearly', autoRenew: false, renewTermMonths: null, noticePeriodDays: 90,
}

describe('mockContracts Lebenszyklus', () => {
  it('anlegen ⇒ Entwurf ohne Nummer, MwSt-Schnappschuss', async () => {
    const api = neu()
    const c = await api.create(basis)
    expect(c.status).toBe('draft')
    expect(c.number).toBeNull()
    expect(c.taxRatePercent).toBe(19)
    expect(c.termMonths).toBe(24)
  })

  it('aktivieren ⇒ Nummer, Start/Ende (Start + Laufzeit), erste Abrechnung = Start', async () => {
    const api = neu()
    const c = await api.create(basis)
    const a = await api.activate(c.id, '2026-03-01')
    expect(a.status).toBe('active')
    expect(a.number).toBe(1)
    expect(a.startOn).toBe('2026-03-01')
    expect(a.endOn).toBe('2028-03-01')      // + 24 Monate
    expect(a.nextInvoiceOn).toBe('2026-03-01')
  })

  it('jetzt abrechnen rückt den Termin ein Jahr weiter; am Ende stoppt es', async () => {
    const api = neu()
    const c = await api.create(basis)
    await api.activate(c.id, '2026-03-01')
    const b1 = await api.billNow(c.id)
    expect(b1.nextInvoiceOn).toBe('2027-03-01')
    const b2 = await api.billNow(c.id)
    expect(b2.nextInvoiceOn).toBeNull()      // Ende erreicht, keine Verlängerung
  })

  it('Auto-Verlängerung verlängert das Ende statt zu stoppen', async () => {
    const api = neu()
    const c = await api.create({ ...basis, termMonths: 12, autoRenew: true, renewTermMonths: 12 })
    await api.activate(c.id, '2026-01-01')
    const b = await api.billNow(c.id)
    expect(b.nextInvoiceOn).toBe('2027-01-01')
    expect(b.endOn).toBe('2028-01-01')
  })

  it('kündigen ⇒ Status gekündigt, keine weitere Abrechnung', async () => {
    const api = neu()
    const c = await api.create(basis)
    await api.activate(c.id)
    const k = await api.cancel(c.id, 'Kunde verkauft')
    expect(k.status).toBe('cancelled')
    expect(k.nextInvoiceOn).toBeNull()
  })

  it('Entwurf lässt sich nicht abrechnen', async () => {
    const api = neu()
    const c = await api.create(basis)
    await expect(api.billNow(c.id)).rejects.toThrow()
  })

  it('summary: MRR/ARR (netto) über aktive Verträge + auslaufende im Fenster', async () => {
    const api = neu()
    // Jährlich 1.200 €, Laufzeit 1 Monat ⇒ läuft bald aus.
    const kurz = await api.create({ ...basis, termMonths: 1, priceCents: 120000, billingInterval: 'yearly' })
    await api.activate(kurz.id)
    // Monatlich 100 € (⇒ 1.200 €/Jahr), lange Laufzeit.
    const lang = await api.create({ ...basis, termMonths: 36, priceCents: 10000, billingInterval: 'monthly' })
    await api.activate(lang.id)

    const s = await api.summary()
    expect(s.activeCount).toBe(2)
    expect(s.arrCents).toBe(240000)   // 1.200 € + 1.200 €
    expect(s.mrrCents).toBe(20000)    // 200 €/Monat
    expect(s.expiring).toHaveLength(1)
    expect(s.expiring[0].title).toBe(basis.title)
  })

  it('PDF liefert einen application/pdf-Blob (Entwurf trägt ENTWURF-Marke)', async () => {
    const api = neu()
    const c = await api.create(basis)
    const blob = await api.downloadPdf(c.id)
    expect(blob.type).toBe('application/pdf')
    const text = await blob.text()
    expect(text).toContain('%PDF')
    expect(text).toContain('ENTWURF')
  })
})
