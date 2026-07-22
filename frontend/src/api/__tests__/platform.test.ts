// @vitest-environment node
// Stufe-2.3 — Wächter gegen relative API-Basis in der nativen App.
import { describe, expect, it } from 'vitest'
import { nativeApiBaseWarning } from '../platform'

describe('nativeApiBaseWarning', () => {
  it('Web ist egal — nie eine Warnung', () => {
    expect(nativeApiBaseWarning(false, '/api/v1')).toBeNull()
    expect(nativeApiBaseWarning(false, undefined)).toBeNull()
  })

  it('nativ + absolute Basis ist ok', () => {
    expect(nativeApiBaseWarning(true, 'https://server.example/api/v1')).toBeNull()
  })

  it('nativ + relative oder fehlende Basis warnt', () => {
    expect(nativeApiBaseWarning(true, '/api/v1')).toContain('ABSOLUTE')
    expect(nativeApiBaseWarning(true, undefined)).toContain('nicht gesetzt')
  })

  it('nativ + Klartext-http warnt (Refresh-Token reist im Body)', () => {
    expect(nativeApiBaseWarning(true, 'http://server.example/api/v1')).toContain('KLARTEXT')
  })
})
