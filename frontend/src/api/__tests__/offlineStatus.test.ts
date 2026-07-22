// @vitest-environment node
import { describe, expect, it } from 'vitest'
import { offlineStatusText } from '../offline'

describe('offlineStatusText (ADR-0039)', () => {
  it('online + nichts ausstehend ⇒ null (Indikator aus)', () => {
    expect(offlineStatusText(true, 0)).toBeNull()
  })
  it('online + ausstehend ⇒ Synchronisierungs-Hinweis (Singular/Plural korrekt)', () => {
    expect(offlineStatusText(true, 3)).toBe('3 Änderungen werden synchronisiert …')
    expect(offlineStatusText(true, 1)).toBe('1 Änderung wird synchronisiert …')
  })
  it('offline ohne ausstehende ⇒ zwischengespeicherter Stand', () => {
    expect(offlineStatusText(false, 0)).toBe('Offline — zwischengespeicherter Stand')
  })
  it('offline mit ausstehenden ⇒ warten auf Verbindung (Plural/Singular)', () => {
    expect(offlineStatusText(false, 2)).toBe('Offline — 2 Änderungen warten auf Verbindung')
    expect(offlineStatusText(false, 1)).toBe('Offline — 1 Änderung wartet auf Verbindung')
  })
})
