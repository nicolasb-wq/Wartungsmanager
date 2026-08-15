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
