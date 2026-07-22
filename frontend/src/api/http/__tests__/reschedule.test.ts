// @vitest-environment node
// ADR-0049 — login-loses Verschieben (HTTP-Client + Mock-Parität). Beweist:
//  * die öffentlichen Endpunkte liegen am API-URSPRUNG unter /reschedule/*
//    (OHNE /api/v1, OHNE Bearer),
//  * ein 422 (Datum außerhalb des Fensters) wird mit dem Server-Grund gemeldet,
//  * der Mock bildet dasselbe Fenster-/Vorschlags-Verhalten ohne Backend nach.
import { afterEach, describe, expect, it, vi } from 'vitest'
import { createHttpReschedule } from '../httpApis'
import { createMockReschedule } from '../../mockReschedule'

interface Captured { url: string; init: RequestInit }
function stubFetch(handler: (url: string, init: RequestInit) => { status: number; body?: unknown }) {
  const calls: Captured[] = []
  global.fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    calls.push({ url, init: init ?? {} })
    const out = handler(url, init ?? {})
    const text = out.body === undefined ? '' : JSON.stringify(out.body)
    return {
      status: out.status,
      ok: out.status >= 200 && out.status < 300,
      text: async () => text,
      json: async () => (text ? JSON.parse(text) : {}),
    } as Response
  }) as typeof fetch
  return calls
}

afterEach(() => { vi.restoreAllMocks() })

const VIEW = {
  customerName: 'Erika Beispiel', assetLabel: 'Gastherme Keller', status: 'due',
  dueFrom: '2027-03-03', dueUntil: '2027-03-28', scheduledStart: null, orgName: 'Muster GmbH',
  alreadyRequestedDate: null, suggestions: ['2027-03-03'], minDate: '2027-03-03', maxDate: '2027-03-28',
}

describe('HTTP-Reschedule-Client', () => {
  it('GET trifft /reschedule/{token} am Ursprung — OHNE /api/v1, OHNE Bearer', async () => {
    const calls = stubFetch(() => ({ status: 200, body: VIEW }))
    const api = createHttpReschedule()
    const v = await api.get('tok-123')
    expect(v.customerName).toBe('Erika Beispiel')
    // Default-Basis '/api/v1' ⇒ Ursprung '' ⇒ Pfad '/reschedule/tok-123'.
    expect(calls[0].url).toBe('/reschedule/tok-123')
    expect(calls[0].url).not.toContain('/api/v1')
    const headers = (calls[0].init.headers ?? {}) as Record<string, string>
    expect(headers.Authorization).toBeUndefined()
  })

  it('POST sendet das Datum und meldet 422 mit dem Server-Grund', async () => {
    const calls = stubFetch((_url, init) => {
      const body = JSON.parse(String(init.body)) as { date: string }
      return body.date === '2027-03-10'
        ? { status: 200, body: { requestedDate: body.date } }
        : { status: 422, body: { detail: 'Bitte ein Datum innerhalb des möglichen Zeitraums wählen.' } }
    })
    const api = createHttpReschedule()
    expect((await api.submit('tok', '2027-03-10')).requestedDate).toBe('2027-03-10')
    expect(JSON.parse(String(calls[0].init.body))).toEqual({ date: '2027-03-10' })
    await expect(api.submit('tok', '2000-01-01')).rejects.toThrow(/innerhalb des möglichen Zeitraums/)
  })
})

describe('Mock-Reschedule (Parität ohne Backend)', () => {
  it('liefert nur Werktags-Vorschläge im Fenster und merkt den Wunsch', async () => {
    const api = createMockReschedule()
    const v = await api.get('demo')
    expect(v.suggestions.length).toBeGreaterThan(0)
    for (const s of v.suggestions) {
      const day = new Date(s + 'T00:00:00').getDay()
      expect(day).not.toBe(0)   // kein Sonntag
      expect(day).not.toBe(6)   // kein Samstag
      expect(s >= v.minDate && s <= v.maxDate).toBe(true)
    }
    const wunsch = v.suggestions[0]
    expect((await api.submit('demo', wunsch)).requestedDate).toBe(wunsch)
    expect((await api.get('demo')).alreadyRequestedDate).toBe(wunsch)
  })

  it('weist ein Datum außerhalb des Fensters ab', async () => {
    const api = createMockReschedule()
    await expect(api.submit('demo', '2000-01-01')).rejects.toThrow(/möglichen Zeitraums/)
  })
})
