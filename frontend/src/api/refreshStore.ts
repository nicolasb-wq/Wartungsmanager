import { createKvStore } from '../lib/idb'

// Stufe-2.2 — Sitzungs-Ablage für den nativen App-Auth-Transport.
//
// Der Browser braucht das NICHT: dort lebt der Refresh-Token im HttpOnly-Cookie
// (für JS unsichtbar) und der Access-Token im RAM. In der nativen App gibt es
// keinen Cookie-Rückweg zum API-Host — deshalb hält die App den Refresh-Token
// selbst, aber in KEYCHAIN/KEYSTORE (nicht localStorage, das ist Klartext).
//
// Zusätzlich wird der letzte Access-Token mitgelegt: So kann die App nach einem
// Offline-Reload aus der sicheren Ablage in die Shell booten, statt auszuloggen
// (der Token-Refresh braucht Netz — das war die dokumentierte 1.3-Grenze).

export interface StoredSession {
  /** Access-Token (JWT, kurzlebig). Für den Offline-Boot; online sofort erneuert. */
  access: string
  /** Refresh-Token (langlebig, rotiert). Reist im Body zu /auth/refresh. */
  refresh: string
  /** ISO-Zeitpunkt, ab dem der Refresh-Token abläuft (nur informativ). */
  expiresAt: string
}

export interface RefreshTokenStore {
  load(): Promise<StoredSession | null>
  save(session: StoredSession): Promise<void>
  clear(): Promise<void>
}

/** Test-/Fallback-Ablage im RAM (kein Sicherheitsanspruch; der Web-Weg nutzt sie nicht). */
export function memoryRefreshTokenStore(): RefreshTokenStore {
  let current: StoredSession | null = null
  return {
    load: () => Promise.resolve(current),
    save: (s) => { current = s; return Promise.resolve() },
    clear: () => { current = null; return Promise.resolve() },
  }
}

/**
 * Web-Ablage (ADR-0024, kehrt die RAM-only-Härtung aus ADR-0018 fürs Web um):
 * persistiert NUR den kurzlebigen (15-min) Access-Token in IndexedDB, damit die
 * Web-App nach einem OFFLINE-Reload direkt in die Sitzung bootet, statt auf den
 * Login zu fallen. Der Refresh-Token bleibt im HttpOnly-Cookie (für JS unsichtbar)
 * — hier wird er NIE abgelegt (refresh: ''). Bewusste Sicherheits-Abwägung: bei
 * einer XSS-Lücke wäre der Access-Token lesbar; abgemildert durch die kurze
 * Lebensdauer und den beim Logout/401 sofort geleerten Speicher.
 */
export function webSessionStore(): RefreshTokenStore {
  const kv = createKvStore()
  const KEY_WEB = 'wm.session.web'
  return {
    load: () => kv.get<StoredSession>('session', KEY_WEB).then((v) => v ?? null),
    save: (s) => kv.set('session', KEY_WEB, s),
    clear: () => kv.delete('session', KEY_WEB),
  }
}

const KEY = 'wm.session'

/**
 * Native sichere Ablage über iOS Keychain / Android Keystore
 * (@aparajita/capacitor-secure-storage). Auf dem Web-Backend des Plugins NICHT
 * benutzt — der Web-Weg läuft über den Cookie-Transport. Die tatsächliche
 * On-Device-Verschlüsselung wird auf dem Gerät verifiziert (Runbook Stufe 2.3).
 */
export function capacitorSecureStore(): RefreshTokenStore {
  // Lazy import, damit das Web-Bundle das Plugin nicht lädt, wenn es nie gebraucht wird.
  const plugin = () => import('@aparajita/capacitor-secure-storage').then((m) => m.SecureStorage)
  return {
    async load() {
      const raw = await (await plugin()).getItem(KEY)
      if (typeof raw !== 'string') return null
      try { return JSON.parse(raw) as StoredSession } catch { return null }
    },
    async save(session) {
      await (await plugin()).setItem(KEY, JSON.stringify(session))
    },
    async clear() {
      await (await plugin()).removeItem(KEY)
    },
  }
}
