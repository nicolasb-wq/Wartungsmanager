// Zahlungen (ADR-0071): der Rechnungs-Mock spiegelt die Backend-Automatik — Teilzahlung lässt die
// Rechnung „gestellt" (offener Rest sinkt), volle Deckung setzt „bezahlt", Löschen macht es rückgängig.
import { describe, expect, it } from 'vitest'
import { createMockInvoices } from '../mockInvoices'

function neu() {
  return createMockInvoices({
    getQuote: async () => { throw new Error('nicht benötigt') },
    customerName: async () => 'Kunde',
    orgDefaults: async () => ({ taxRatePercent: 19, smallBusiness: false, paymentTermDays: 14 }),
    consumeMaterial: () => {},
  })
}

async function gestellteRechnung() {
  const api = neu()
  const inv = await api.create({ customerId: 'c1' })
  await api.update(inv.id, { lines: [{ description: 'Arbeit', quantity: 1, unitPriceCents: 40000 }] })
  await api.setStatus(inv.id, 'issued')   // brutto 47.600 (400 € + 19 %)
  return { api, id: inv.id }
}

describe('mockInvoices Zahlungen', () => {
  it('Teilzahlung senkt den offenen Betrag, Rechnung bleibt gestellt', async () => {
    const { api, id } = await gestellteRechnung()
    const d = await api.addPayment(id, { amountCents: 20000 })
    expect(d.status).toBe('issued')
    expect(d.paidCents).toBe(20000)
    expect(d.openCents).toBe(27600)
    expect(d.payments).toHaveLength(1)
  })

  it('volle Deckung setzt automatisch „bezahlt"', async () => {
    const { api, id } = await gestellteRechnung()
    await api.addPayment(id, { amountCents: 20000 })
    const d = await api.addPayment(id, { amountCents: 27600 })
    expect(d.status).toBe('paid')
    expect(d.openCents).toBe(0)
    expect(d.paidCents).toBe(47600)
    expect(d.paidOn).not.toBeNull()
  })

  it('Löschen einer Zahlung macht „bezahlt" rückgängig', async () => {
    const { api, id } = await gestellteRechnung()
    const nachVoll = await api.addPayment(id, { amountCents: 47600 })
    expect(nachVoll.status).toBe('paid')
    const d = await api.deletePayment(id, nachVoll.payments[0].id)
    expect(d.status).toBe('issued')
    expect(d.openCents).toBe(47600)
    expect(d.paidOn).toBeNull()
  })

  it('Entwurf nimmt keine Zahlung an', async () => {
    const api = neu()
    const inv = await api.create({ customerId: 'c1' })
    await expect(api.addPayment(inv.id, { amountCents: 1000 })).rejects.toThrow()
  })
})
