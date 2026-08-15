import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError, apiFetch, apiFetchOrNull, setAuthToken } from '../client'

// Stubt global fetch mit einer echten Response — prüft die Fehler-Übersetzung des
// HTTP-Kerns (client.ts) OHNE laufenden Server (der Durchstich deckt den Live-Pfad).
function stubFetch(res: Response) {
  const mock = vi.fn().mockResolvedValue(res)
  vi.stubGlobal('fetch', mock)
  return mock
}

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } })

/** apiFetch aufrufen und den geworfenen ApiError typisiert zurückgeben. */
async function catchApiError(p: Promise<unknown>): Promise<ApiError> {
  try { await p; throw new Error('erwartete einen ApiError, bekam Erfolg') }
  catch (e) { if (e instanceof ApiError) return e; throw e }
}

describe('apiFetch — 404-Behandlung (Detail-Erhalt)', () => {
  afterEach(() => { vi.unstubAllGlobals(); setAuthToken(null) })

  it('erhält das RFC-7807-detail eines 404 statt des Standardtexts', async () => {
    stubFetch(json(404, { title: 'Nicht gefunden', detail: 'Rechnung #42 wurde bereits storniert.' }))
    const err = await catchApiError(apiFetch('/invoices/42'))
    expect(err.status).toBe(404)
    expect(err.message).toBe('Rechnung #42 wurde bereits storniert.')
    expect(err.detail).toBe('Rechnung #42 wurde bereits storniert.')
  })

  it('fällt auf „Nicht gefunden." zurück, wenn der 404 keinen Body trägt', async () => {
    stubFetch(new Response(null, { status: 404 }))
    const err = await catchApiError(apiFetch('/invoices/42'))
    expect(err.status).toBe(404)
    expect(err.message).toBe('Nicht gefunden.')
    expect(err.detail).toBeUndefined()
  })

  it('apiFetchOrNull mappt 404 weiterhin auf null — unabhängig vom Detail', async () => {
    stubFetch(json(404, { detail: 'egal' }))
    expect(await apiFetchOrNull('/invoices/42')).toBeNull()
  })
})

describe('apiFetch — Wartungsfenster überbrücken (rollierender Deploy)', () => {
  afterEach(() => { vi.unstubAllGlobals(); setAuthToken(null); vi.useRealTimers() })

  /** Erst n-mal `status`, dann Erfolg. */
  function stubFolge(status: number, male: number, erfolg: unknown = { ok: true }) {
    let rest = male
    const mock = vi.fn().mockImplementation(() => Promise.resolve(
      rest-- > 0
        ? new Response(null, { status })
        : new Response(JSON.stringify(erfolg), { status: 200, headers: { 'Content-Type': 'application/json' } }),
    ))
    vi.stubGlobal('fetch', mock)
    return mock
  }

  it('wiederholt ein GET über eine kurze Nichtverfügbarkeit hinweg (503 ⇒ Erfolg)', async () => {
    // Während der Datenbank-Wartung meldet der Proxy 503. Der Nutzer soll das als
    // kurze Verzögerung erleben, nicht als Fehlerseite.
    const mock = stubFolge(503, 2, { status: 'da' })
    await expect(apiFetch('/tasks')).resolves.toEqual({ status: 'da' })
    expect(mock).toHaveBeenCalledTimes(3)
  })

  it('wiederholt auch nach einem Netzwerkabbruch (Verbindung kam nie zustande)', async () => {
    let erster = true
    const mock = vi.fn().mockImplementation(() => {
      if (erster) { erster = false; return Promise.reject(new TypeError('Failed to fetch')) }
      return Promise.resolve(new Response(JSON.stringify({ ok: 1 }), {
        status: 200, headers: { 'Content-Type': 'application/json' } }))
    })
    vi.stubGlobal('fetch', mock)
    await expect(apiFetch('/tasks')).resolves.toEqual({ ok: 1 })
    expect(mock).toHaveBeenCalledTimes(2)
  })

  it('wiederholt ein POST NICHT ohne Idempotency-Key', async () => {
    // Der Server könnte den Aufruf schon ausgeführt haben und nur die Antwort verloren
    // haben. Ein zweiter Lauf erzeugte eine doppelte Rechnung oder einen doppelten Termin.
    const mock = stubFolge(503, 1)
    const err = await catchApiError(apiFetch('/invoices', { method: 'POST', body: {} }))
    expect(err.status).toBe(503)
    expect(mock).toHaveBeenCalledTimes(1)
  })

  it('wiederholt ein POST MIT Idempotency-Key (der Server erkennt die Wiederholung)', async () => {
    const mock = stubFolge(503, 1, { id: 'p1' })
    await expect(apiFetch('/tasks/t1/protocol',
      { method: 'POST', body: {}, idempotencyKey: 'k-1' })).resolves.toEqual({ id: 'p1' })
    expect(mock).toHaveBeenCalledTimes(2)
  })

  it('wiederholt einen echten Fehler NICHT (422 bleibt 422, keine Verzögerung)', async () => {
    const mock = stubFolge(422, 1)
    const err = await catchApiError(apiFetch('/tasks'))
    expect(err.status).toBe(422)
    expect(mock).toHaveBeenCalledTimes(1)
  })

  it('gibt nach begrenzten Versuchen auf, statt endlos zu hängen', async () => {
    const mock = stubFolge(503, 99)
    const err = await catchApiError(apiFetch('/tasks'))
    expect(err.status).toBe(503)
    expect(mock).toHaveBeenCalledTimes(4)   // 1 Versuch + 3 Wiederholungen
  })
})
