import { describe, expect, it } from 'vitest'
import { ampelFor } from '../ampel'

const HEUTE = '2026-07-07'

describe('Ampel-Klassifikation (spiegelt WeeklyDigest-Regeln)', () => {
  it('offene Aufgabe mit abgelaufenem Fenster ist überfällig — egal welcher offene Status', () => {
    expect(ampelFor('due', '2026-06-30', '2026-06-01', HEUTE)).toBe('overdue')
    expect(ampelFor('scheduled', '2026-06-30', '2026-06-01', HEUTE)).toBe('overdue')
  })
  it('abgeschlossen/storniert ist NIE überfällig', () => {
    expect(ampelFor('completed', '2026-06-30', '2026-06-01', HEUTE)).toBe('ok')
    expect(ampelFor('cancelled', '2026-06-30', '2026-06-01', HEUTE)).toBe('ok')
  })
  it('fällig im aktuellen Monat ⇒ warn; künftiger Monat ⇒ ok', () => {
    expect(ampelFor('due', '2026-07-31', '2026-07-01', HEUTE)).toBe('warn')
    expect(ampelFor('due', '2026-08-31', '2026-08-01', HEUTE)).toBe('ok')
  })
  it('terminiert im aktuellen Monat ist ok (Planung steht) — nicht warn', () => {
    expect(ampelFor('scheduled', '2026-07-31', '2026-07-01', HEUTE)).toBe('ok')
  })
  it('Fenstergrenze: letzter Fälligkeitstag ist noch nicht überfällig', () => {
    expect(ampelFor('due', '2026-07-07', '2026-07-01', HEUTE)).toBe('warn')
  })
})
