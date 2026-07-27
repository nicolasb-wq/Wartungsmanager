import { describe, expect, it } from 'vitest'
import {
  formatCents, grossCents, lineCents, parseEuroToCents, roundHalfAwayFromZero, subtotalCents, taxCents,
} from '../money'

describe('money', () => {
  it('lineCents = Menge × Einzelpreis (gerundet)', () => {
    expect(lineCents(2.5, 1000)).toBe(2500)
    expect(lineCents(1, 1250)).toBe(1250)
    expect(lineCents(1.5, 1001)).toBe(1502)   // 1501,5 ⇒ 1502
  })

  it('Zwischensumme, MwSt (0 bei Kleinunternehmer), Brutto', () => {
    const lines = [{ quantity: 2, unitPriceCents: 1000 }, { quantity: 1, unitPriceCents: 500 }]
    expect(subtotalCents(lines)).toBe(2500)
    expect(taxCents(2500, 19, false)).toBe(475)
    expect(taxCents(2500, 19, true)).toBe(0)          // Kleinunternehmer
    expect(grossCents(2500, 19, false)).toBe(2975)
    expect(grossCents(2500, 19, true)).toBe(2500)
  })

  it('formatCents als de-DE-Euro', () => {
    expect(formatCents(123456)).toMatch(/1\.234,56/)
    expect(formatCents(0)).toMatch(/0,00/)
  })

  it('parseEuroToCents akzeptiert Komma/Punkt, lehnt Unsinn ab', () => {
    expect(parseEuroToCents('12,50')).toBe(1250)
    expect(parseEuroToCents('12.50')).toBe(1250)
    expect(parseEuroToCents('12')).toBe(1200)
    expect(parseEuroToCents(' 1.000,00 € ')).toBe(null)   // Tausenderpunkt nicht unterstützt (bewusst simpel)
    expect(parseEuroToCents('')).toBe(null)
    expect(parseEuroToCents('-5')).toBe(null)
    expect(parseEuroToCents('abc')).toBe(null)
  })

  it('rundet kaufmännisch von der Null weg — deckungsgleich mit dem Backend (auch negativ)', () => {
    // Positive Halbwerte: wie Math.round (aufrunden).
    expect(roundHalfAwayFromZero(2.5)).toBe(3)
    expect(roundHalfAwayFromZero(2.4)).toBe(2)
    // Negative Halbwerte: von der Null weg (Math.round läge hier bei -2 → Backend-Drift).
    expect(roundHalfAwayFromZero(-2.5)).toBe(-3)
    expect(roundHalfAwayFromZero(-2.4)).toBe(-2)
    // Gutschrift-/Rabattzeile mit gebrochenem negativen Cent-Betrag: 0,5 × −2551 = −1275,5.
    expect(lineCents(0.5, -2551)).toBe(-1276)
  })
})
