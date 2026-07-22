// @vitest-environment node
// Stufe-2.2 — App-Auth-Transport (Body + sichere Ablage), gegen ein gestubbtes
// fetch. Beweist: der Refresh-Token reist im Body mit „X-Auth-Transport: body",
// wird in der (hier: Memory-)Ablage gehalten, rotiert online, bootet offline aus
// der Ablage und wird bei 401 verworfen.
import { afterEach, describe, expect, it, vi } from 'vitest'
import { createHttpAuth } from '../httpApis'
import { memoryRefreshTokenStore } from '../../refreshStore'

interface Captured { url: string; init: RequestInit }
function stubFetch(handler: (url: string, init: RequestInit) => { status: number; body?: unknown } | 'network') {
  const calls: Captured[] = []
  global.fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    calls.push({ url, init: init ?? {} })
    const out = handler(url, init ?? {})
    if (out === 'network') throw new TypeError('Failed to fetch')   // ⇒ ApiError(0)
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

const bodyOf = (c: Captured) => JSON.parse(String(c.init.body))
const headerOf = (c: Captured, k: string) => (c.init.headers as Record<string, string>)[k]
const SESSION = { token: 'access-1', refreshToken: 'refresh-1', refreshExpiresAt: '2099-01-01T00:00:00Z' }

afterEach(() => { vi.restoreAllMocks() })

describe('App-Auth-Transport (body)', () => {
  it('login legt Sitzung sicher ab und sendet KEIN Refresh im Body', async () => {
    const store = memoryRefreshTokenStore()
    const calls = stubFetch(() => ({ status: 200, body: SESSION }))
    const auth = createHttpAuth({ transport: 'body', store })

    const s = await auth.login('a@b.de', 'passwort-123456')

    expect(s.token).toBe('access-1')
    expect(headerOf(calls[0], 'X-Auth-Transport')).toBe('body')
    expect(bodyOf(calls[0])).not.toHaveProperty('refreshToken')   // Login schickt keinen
    expect(await store.load()).toEqual({ access: 'access-1', refresh: 'refresh-1', expiresAt: SESSION.refreshExpiresAt })
  })

  it('restore rotiert online: sendet den abgelegten Refresh, speichert den neuen', async () => {
    const store = memoryRefreshTokenStore()
    await store.save({ access: 'old-a', refresh: 'refresh-1', expiresAt: SESSION.refreshExpiresAt })
    const rotated = { token: 'access-2', refreshToken: 'refresh-2', refreshExpiresAt: '2099-02-02T00:00:00Z' }
    const calls = stubFetch(() => ({ status: 200, body: rotated }))
    const auth = createHttpAuth({ transport: 'body', store })

    const s = await auth.restore()

    expect(s?.token).toBe('access-2')
    expect(bodyOf(calls[0]).refreshToken).toBe('refresh-1')        // ALTEN Token vorgelegt
    expect(await store.load()).toEqual({ access: 'access-2', refresh: 'refresh-2', expiresAt: rotated.refreshExpiresAt })
  })

  it('restore bootet OFFLINE aus der sicheren Ablage (Netzfehler ⇒ kein Logout)', async () => {
    const store = memoryRefreshTokenStore()
    await store.save({ access: 'access-1', refresh: 'refresh-1', expiresAt: SESSION.refreshExpiresAt })
    stubFetch(() => 'network')
    const auth = createHttpAuth({ transport: 'body', store })

    const s = await auth.restore()

    expect(s?.token).toBe('access-1')                              // aus der Ablage gebootet
    expect(await store.load()).not.toBeNull()                      // Sitzung bleibt erhalten
  })

  it('restore verwirft die Sitzung bei 401 (rotiert/widerrufen)', async () => {
    const store = memoryRefreshTokenStore()
    await store.save({ access: 'access-1', refresh: 'refresh-1', expiresAt: SESSION.refreshExpiresAt })
    stubFetch(() => ({ status: 401, body: { title: 'Nicht angemeldet' } }))
    const auth = createHttpAuth({ transport: 'body', store })

    expect(await auth.restore()).toBeNull()
    expect(await store.load()).toBeNull()                          // Ablage geleert
  })

  it('restore ohne Ablage macht KEINEN Netz-Call', async () => {
    const store = memoryRefreshTokenStore()
    const calls = stubFetch(() => ({ status: 200, body: SESSION }))
    const auth = createHttpAuth({ transport: 'body', store })

    expect(await auth.restore()).toBeNull()
    expect(calls).toHaveLength(0)
  })

  it('logout legt den abgelegten Refresh vor und leert die Ablage', async () => {
    const store = memoryRefreshTokenStore()
    await store.save({ access: 'access-1', refresh: 'refresh-1', expiresAt: SESSION.refreshExpiresAt })
    const calls = stubFetch(() => ({ status: 204 }))
    const auth = createHttpAuth({ transport: 'body', store })

    await auth.logout()

    expect(bodyOf(calls[0]).refreshToken).toBe('refresh-1')
    expect(await store.load()).toBeNull()
  })
})

describe('Web-Auth-Transport (cookie) + Offline-Reload (ADR-0024)', () => {
  const COOKIE_SESSION = { token: 'web-access-1' }

  it('login persistiert NUR den Access-Token (kein Refresh im Web-Store)', async () => {
    const store = memoryRefreshTokenStore()
    stubFetch(() => ({ status: 200, body: COOKIE_SESSION }))
    const auth = createHttpAuth({ store })   // Default-Transport = cookie

    const s = await auth.login('a@b.de', 'passwort-123456')

    expect(s.token).toBe('web-access-1')
    const stored = await store.load()
    expect(stored?.access).toBe('web-access-1')
    expect(stored?.refresh).toBe('')          // Refresh bleibt im HttpOnly-Cookie, NIE im Store
  })

  it('restore bootet OFFLINE aus dem persistierten Access-Token statt auszuloggen', async () => {
    const store = memoryRefreshTokenStore()
    await store.save({ access: 'web-access-1', refresh: '', expiresAt: '' })
    const calls = stubFetch(() => 'network')   // /auth/refresh scheitert am Netz
    const auth = createHttpAuth({ store })

    const s = await auth.restore()

    expect(s?.token).toBe('web-access-1')       // Sitzung überlebt den Offline-Reload
    expect(calls).toHaveLength(1)               // hat es online versucht …
    expect(await store.load()).not.toBeNull()   // … Ablage bleibt erhalten
  })

  it('restore OFFLINE ohne persistierte Sitzung ⇒ null (Anmeldeseite)', async () => {
    const store = memoryRefreshTokenStore()
    stubFetch(() => 'network')
    const auth = createHttpAuth({ store })
    expect(await auth.restore()).toBeNull()
  })

  it('restore mit 401 (Cookie tot) leert den Web-Store', async () => {
    const store = memoryRefreshTokenStore()
    await store.save({ access: 'web-access-1', refresh: '', expiresAt: '' })
    stubFetch(() => ({ status: 401, body: { title: 'Nicht angemeldet' } }))
    const auth = createHttpAuth({ store })

    expect(await auth.restore()).toBeNull()
    expect(await store.load()).toBeNull()       // kompromittierte/abgelaufene Sitzung entfernt
  })

  it('logout leert den Web-Store', async () => {
    const store = memoryRefreshTokenStore()
    await store.save({ access: 'web-access-1', refresh: '', expiresAt: '' })
    stubFetch(() => ({ status: 204 }))
    const auth = createHttpAuth({ store })

    await auth.logout()
    expect(await store.load()).toBeNull()
  })
})
