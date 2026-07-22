import { describe, expect, it } from 'vitest'
import { createMockTechnicians } from '../mockTechnicians'

describe('mockTechnicians (④a Demo-Parität)', () => {
  it('liefert Techniker mit Auslastung, Kunden und Terminen', async () => {
    const list = await createMockTechnicians().overview()
    expect(list.length).toBeGreaterThan(0)
    for (const t of list) {
      expect(t.name).toBeTruthy()
      // Zähler sind konsistent (nicht negativ), Termine tragen Pflichtfelder.
      expect(t.upcomingCount).toBeGreaterThanOrEqual(0)
      expect(t.openCount).toBeGreaterThanOrEqual(t.customers.length === 0 ? 0 : 0)
      for (const a of [...t.upcoming, ...t.recentPast]) {
        expect(a.customerName).toBeTruthy()
        expect(() => new Date(a.start).toISOString()).not.toThrow()
      }
    }
    // Der erste Techniker ist stärker ausgelastet als der zweite (für die Balken-Demo).
    expect(list[0].upcomingCount).toBeGreaterThanOrEqual(list[1].upcomingCount)
  })
})
