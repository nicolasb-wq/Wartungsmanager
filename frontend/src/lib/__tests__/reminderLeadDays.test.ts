// @vitest-environment node
import { describe, expect, it } from 'vitest'
import { formatLeadDays, parseLeadDays, sameLeadDays } from '../reminderLeadDays'

describe('parseLeadDays (ADR-0048)', () => {
  it('normalisiert: eindeutig + absteigend', () => {
    expect(parseLeadDays('1, 7, 2, 7')).toEqual([7, 2, 1])
  })
  it('akzeptiert verschiedene Trenner (Komma, Semikolon, Leerzeichen)', () => {
    expect(parseLeadDays('7; 2  1')).toEqual([7, 2, 1])
  })
  it('leer ⇒ null', () => {
    expect(parseLeadDays('   ')).toBeNull()
  })
  it('Wert außerhalb 1..90 ⇒ null', () => {
    expect(parseLeadDays('7, 0')).toBeNull()
    expect(parseLeadDays('91')).toBeNull()
  })
  it('keine Zahl ⇒ null', () => {
    expect(parseLeadDays('7, morgen')).toBeNull()
  })
  it('mehr als 5 Stufen ⇒ null', () => {
    expect(parseLeadDays('30,20,14,7,2,1')).toBeNull()
  })
  it('hex/exponential werden NICHT als Tageszahl akzeptiert', () => {
    expect(parseLeadDays('0x10')).toBeNull()   // Number('0x10') wäre 16
    expect(parseLeadDays('1e1')).toBeNull()    // Number('1e1') wäre 10
    expect(parseLeadDays('7, 0x2')).toBeNull()
  })
  it('formatLeadDays ist die Umkehrung fürs Feld', () => {
    expect(formatLeadDays([7, 2, 1])).toBe('7, 2, 1')
  })
  it('sameLeadDays vergleicht wertweise', () => {
    expect(sameLeadDays([7, 2, 1], [7, 2, 1])).toBe(true)
    expect(sameLeadDays([7, 2, 1], [7, 2])).toBe(false)
  })
})
