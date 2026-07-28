// C5 (AP 2.1): Auth-Zustand der App. Der Access-Token lebt NUR im RAM (im
// HTTP-Client, via setAuthToken) — der Refresh-Token im HttpOnly-Cookie. Beim
// Laden wird EINMAL still refresht (restore): besteht eine Sitzung, springt die
// App direkt in die Shell; sonst erscheint die Anmeldeseite. Ein Timer erneuert
// den kurzlebigen Access-Token (15 min) rechtzeitig, damit lange Sitzungen nicht
// mitten in der Arbeit 401 laufen.
import {
  createContext, useCallback, useContext, useEffect, useRef, useState,
  type ReactNode,
} from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { authApi, meApi } from '../api'
import { cachedRead } from '../api/offlineReads'
import { pauseOfflineSync, resumeOfflineSync } from '../api/offline'
import { getAuthToken, setAuthToken, setUnauthorizedHandler } from '../api/http/client'
import { clearAllOfflineData } from '../lib/idb'
import { subjectFromJwt } from '../lib/jwt'
import type { Me } from '../api/types'

interface AuthState {
  status: 'loading' | 'anonymous' | 'authenticated'
  /** Profil des eingeloggten Nutzers (Rolle steuert z. B. die Benutzerverwaltung). */
  me: Me | null
  /** Nur Administrator — Systemverwaltung (Benutzer, Org, Audit, DSGVO). */
  isAdmin: boolean
  /** Tagesgeschäft: CRM, Anlagen, Planung/Dispo, Auswertungen, Lager. Spiegelt die
   * Backend-Policy „office": Administrator, Geschäftsführer, Disponent, Büro. */
  isOffice: boolean
  /** Verkauf/Faktura (Angebote, Rechnungen, Verträge). Spiegelt „billing": Administrator,
   * Geschäftsführer, Büro — Disponent AUSGENOMMEN (plant, fakturiert nicht). */
  canBill: boolean
  register(orgName: string, email: string, password: string): Promise<void>
  login(email: string, password: string): Promise<void>
  logout(): Promise<void>
  /** Profil neu laden (z. B. nach Testmodus-Umschalten, damit das Banner stimmt). */
  refreshMe(): Promise<void>
}

const AuthContext = createContext<AuthState | null>(null)

// Access-Token lebt 15 min (TokenService); früh genug erneuern, mit Puffer.
const REFRESH_INTERVAL_MS = 12 * 60 * 1000

// Sicherheit (Tenant-Isolation): letzte am Gerät angemeldete Identität (User-Id).
// Meldet sich ein ANDERER Nutzer/Betrieb an, werden alle Offline-Daten der
// Vorsitzung verworfen („Nach Mandantenwechsel offene Entwürfe verwerfen",
// CLAUDE.md). Nur eine UUID, kein Geheimnis — localStorage überlebt den Logout,
// damit der Vergleich beim nächsten Login möglich ist.
const LAST_IDENTITY_KEY = 'wm.lastIdentity'

function readLastIdentity(): string | null {
  try { return localStorage.getItem(LAST_IDENTITY_KEY) } catch { return null }
}
function writeLastIdentity(id: string): void {
  try { localStorage.setItem(LAST_IDENTITY_KEY, id) } catch { /* Storage gesperrt — dann eben ohne */ }
}

/** AUTORITATIVE Identität (User-Id) aus dem JWT-`sub` des Access-Tokens — NICHT aus
 *  dem cache-gestützten /me (das fehl-offen einen alten Stand liefern könnte). */
function identityFromToken(): string | null {
  return subjectFromJwt(getAuthToken())
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthState['status']>('loading')
  const [me, setMe] = useState<Me | null>(null)
  const timer = useRef<ReturnType<typeof setInterval> | null>(null)
  const qc = useQueryClient()

  // Profil laden, sobald ein Token gesetzt ist (Rolle steuert die UI). Ein Fehler
  // hier sperrt nicht aus — die App läuft, nur die Admin-Bereiche bleiben verborgen.
  // ADR-0024: über den Read-Cache, damit nach einem OFFLINE-Reload die Rolle
  // (office/admin) aus dem letzten Online-Stand erhalten bleibt statt auf null zu fallen.
  const loadMe = useCallback(async (): Promise<Me | null> => {
    try { const m = await cachedRead('me', () => meApi.get()); setMe(m); return m }
    catch { setMe(null); return null }
  }, [])

  // Hat sich die am Gerät angemeldete Identität geändert, ALLE Offline-Daten der
  // Vorsitzung verwerfen (Read-Caches, Entwürfe, Fotos, Outboxen) + Query-Cache leeren.
  // Identität kommt aus dem JWT (autoritativ), NICHT aus /me. MUSS VOR loadMe laufen,
  // damit der Wipe nicht das gerade frisch gecachte neue /me wieder löscht.
  // Der 'session'-Store bleibt — er hält bereits den Token DIESER Anmeldung.
  const reconcileIdentity = useCallback(async () => {
    const id = identityFromToken()
    if (!id) return   // kein gültiges Token ⇒ nichts abzugleichen
    if (readLastIdentity() !== id) {
      await clearAllOfflineData({ keep: ['session'] })
      qc.clear()
    }
    writeLastIdentity(id)
  }, [qc])

  const stopTimer = useCallback(() => {
    if (timer.current) { clearInterval(timer.current); timer.current = null }
  }, [])

  // Sitzung ist tot (abgelaufen/widerrufen): Timer stoppen, RAM-Token löschen,
  // zurück zur Anmeldeseite — statt stiller 401-Fehler quer durch die App.
  const becomeAnonymous = useCallback(() => {
    stopTimer()
    pauseOfflineSync()   // Sitzung tot: bis zur nächsten Anmeldung nichts flushen.
    setAuthToken(null)
    setMe(null)
    qc.clear()   // Query-Cache leeren: kein Mandanten-Bleed in die nächste Sitzung.
    setStatus('anonymous')
  }, [stopTimer, qc])

  const startTimer = useCallback(() => {
    stopTimer()
    // Proaktive Erneuerung; scheitert sie (Refresh-Token weg/rotiert), ausloggen.
    timer.current = setInterval(() => {
      void authApi.restore().then((s) => { if (!s) becomeAnonymous() })
    }, REFRESH_INTERVAL_MS)
  }, [stopTimer, becomeAnonymous])

  // Ein 401 auf eine authentifizierte Anfrage (Sitzung tot) → zurück zur Anmeldung.
  useEffect(() => {
    setUnauthorizedHandler(() => becomeAnonymous())
    return () => setUnauthorizedHandler(null)
  }, [becomeAnonymous])

  // Stiller Wiedereinstieg beim ersten Laden. Sync WÄHREND des Wiedereinstiegs
  // anhalten: authApi.restore() setzt den Token, und bis reconcileIdentity gelaufen
  // ist, dürfen keine Outbox-Einträge unter der (evtl. fremden) Sitzung flushen.
  useEffect(() => {
    let cancelled = false
    pauseOfflineSync()
    void authApi.restore().then(async (session) => {
      try {
        if (cancelled) return
        if (session) {
          await reconcileIdentity()   // VOR loadMe: bei Wechsel erst verwerfen
          await loadMe()
          setStatus('authenticated'); startTimer()
        } else setStatus('anonymous')
      } finally { resumeOfflineSync() }
    })
    return () => { cancelled = true; stopTimer() }
  }, [startTimer, stopTimer, loadMe, reconcileIdentity])

  const register = useCallback(async (orgName: string, email: string, password: string) => {
    pauseOfflineSync()
    try {
      await authApi.register(orgName, email, password)
      await reconcileIdentity()   // vor loadMe
      await loadMe()
      setStatus('authenticated'); startTimer()
    } finally { resumeOfflineSync() }
  }, [startTimer, loadMe, reconcileIdentity])

  const login = useCallback(async (email: string, password: string) => {
    // Sync anhalten, bis die Identität feststeht: sonst könnten in der Lücke
    // zwischen „Token gesetzt" und „Identität geprüft/verworfen" die Outbox-
    // Einträge der Vorsitzung unter der neuen Anmeldung an den Server gehen.
    pauseOfflineSync()
    try {
      await authApi.login(email, password)
      await reconcileIdentity()   // VOR loadMe: erst bei Wechsel verwerfen, dann neues /me cachen
      await loadMe()
      setStatus('authenticated'); startTimer()
    } finally { resumeOfflineSync() }
  }, [startTimer, loadMe, reconcileIdentity])

  const logout = useCallback(async () => {
    stopTimer()
    pauseOfflineSync()
    // Server-Logout darf das LOKALE Aufräumen nicht verhindern: scheitert der
    // Aufruf (Netz weg), muss die Sitzung am Gerät trotzdem enden — sonst bliebe
    // der Nutzer scheinbar angemeldet und die Daten der Sitzung lägen weiter vor.
    try { await authApi.logout() } catch { /* lokal trotzdem abmelden */ }
    setMe(null)
    qc.clear()   // Query-Cache leeren, bevor ein anderer Betrieb sich anmeldet.
    setStatus('anonymous')
  }, [stopTimer, qc])

  // Rolle → Berechtigung. Spiegelt exakt die Backend-Policies (Program.cs): eine
  // abweichende Freigabe im Frontend führte nur zu 403 am Server, nie zu echtem Zugriff.
  const role = me?.role
  const isOffice = role === 'admin' || role === 'office'
    || role === 'geschaeftsfuehrer' || role === 'disponent'
  const canBill = role === 'admin' || role === 'office' || role === 'geschaeftsfuehrer'

  return (
    <AuthContext.Provider value={{
      status, me, isAdmin: role === 'admin', isOffice, canBill,
      register, login, logout, refreshMe: async () => { await loadMe() },
    }}>
      {children}
    </AuthContext.Provider>
  )
}

export function useAuth(): AuthState {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth muss innerhalb von <AuthProvider> stehen.')
  return ctx
}
