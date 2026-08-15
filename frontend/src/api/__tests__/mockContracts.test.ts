// ADR-0076: der Wartungsvertrags-Mock spiegelt den Backend-Lebenszyklus (Entwurf → Aktiv → Abrechnen
// → Gekündigt) inkl. Laufzeit/Termin-Mathematik.
import { describe, expect, it } from 'vitest'
import { createMockContracts } from '../mockContracts'
import type { ContractInput } from '../types'

function neu() {
  return createMockContracts({
    customerName: async () => 'Kunde',
    taxSettings: async () => ({ taxRatePercent: 19, smallBusiness: false }),
    customerAssets: async () => [
      { assetId: 'a1', label: 'Gastherme', propertyLabel: 'Haus', defaultIntervalMonths: 12 },
      { assetId: 'a2', label: 'Wärmepumpe', propertyLabel: 'Haus', defaultIntervalMonths: 24 },
    ],
  })
}

const basis: ContractInput = {
  customerId: 'c1', title: 'Heizungswartung', termMonths: 24, priceCents: 30000, discountPercent: 0,
  priceIndexPercent: 0, billingInterval: 'yearly', autoRenew: false, renewTermMonths: null, noticePeriodDays: 90,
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

  it('driftfreie Monatsabrechnung: Start am 31. rastet aufs Monatsende, nicht in den Folgemonat', async () => {
    // Parität zu ContractMath (Backend, F1/V2-B6): ein monatlicher Vertrag ab dem 31. rechnet
    // Feb 28 (2026 kein Schaltjahr) und dann Mär 31 ab — NIE 03-03 (Überlauf). Vorher lief die
    // Mock-Vorschau (addMonths via setUTCMonth) über und wich damit vom Server ab.
    const api = neu()
    const c = await api.create({ ...basis, termMonths: 24, billingInterval: 'monthly' })
    const a = await api.activate(c.id, '2026-01-31')
    expect(a.nextInvoiceOn).toBe('2026-01-31')   // erste Periode = Start
    const b1 = await api.billNow(c.id)
    expect(b1.nextInvoiceOn).toBe('2026-02-28')   // NICHT 2026-03-03
    const b2 = await api.billNow(c.id)
    expect(b2.nextInvoiceOn).toBe('2026-03-31')   // driftfrei vom Start, wieder Monatsende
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

  it('Anlagen-Abdeckung: zuordnen, Fremd-Anlage ablehnen, Pläne erzeugen (idempotent)', async () => {
    const api = neu()
    const c = await api.create(basis)

    // Zunächst beide Anlagen ohne Abdeckung, ohne Plan.
    let cover = await api.assets(c.id)
    expect(cover).toHaveLength(2)
    expect(cover.every((r) => !r.inContract && !r.hasActivePlan)).toBe(true)

    // Fremde Anlage ⇒ 422.
    await expect(api.setAssets(c.id, ['fremd'])).rejects.toThrow()

    // Eine zuordnen.
    cover = await api.setAssets(c.id, ['a1'])
    expect(cover.find((r) => r.assetId === 'a1')!.inContract).toBe(true)
    expect(cover.find((r) => r.assetId === 'a2')!.inContract).toBe(false)

    // Pläne erzeugen ⇒ genau die abgedeckte Anlage bekommt einen Plan.
    expect((await api.generatePlans(c.id)).created).toBe(1)
    expect((await api.generatePlans(c.id)).created).toBe(0)   // idempotent
    cover = await api.assets(c.id)
    expect(cover.find((r) => r.assetId === 'a1')!.hasActivePlan).toBe(true)
  })

  it('Rabatt: effektiver Preis reduziert; ARR nutzt den effektiven Preis', async () => {
    const api = neu()
    const c = await api.create({ ...basis, priceCents: 30000, discountPercent: 10 })
    expect(c.discountPercent).toBe(10)
    expect(c.effectivePriceCents).toBe(27000)   // 300 € − 10 %
    await api.activate(c.id)
    const s = await api.summary()
    expect(s.arrCents).toBe(27000)   // jährlich, effektiv 270 €
  })

  it('Preisgleitklausel: Feld wird übernommen', async () => {
    const api = neu()
    const c = await api.create({ ...basis, priceIndexPercent: 3 })
    expect(c.priceIndexPercent).toBe(3)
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
