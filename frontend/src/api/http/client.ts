// A4: HTTP-Client-Kern für den Real-Modus (VITE_API_MODE=real).
// Gegen docs/api-contract.md typisiert. Bewusst KEIN axios o.Ä. — fetch reicht,
// hält das Bundle klein. Integrationsgetestet wird erst in Phase C gegen die
// echte API; hier zählt: kompiliert, typkonform, Verträge korrekt abgebildet.

// Stufe-1 (Multi-Plattform): Die API lebt unter /api/v1 (der frühere /api-
// Übergangs-Alias ist serverseitig entfernt). Native Builds setzen VITE_API_BASE
// absolut (https://SERVER/api/v1).
const BASE = (import.meta.env.VITE_API_BASE as string | undefined) ?? '/api/v1'

// Stufe-1: Client-Version für das Min-Client-Gate. Der Server kann eine zu alte
// App mit 426 abweisen (heute Floor 0.0.0 ⇒ nie). Native Apps setzen hier später
// ihre Build-Version; die Web-App meldet ihre.
const CLIENT_VERSION = (import.meta.env.VITE_APP_VERSION as string | undefined) ?? '1.0.0'

/** RFC-7807-Fehler aus dem Backend, in eine Exception mit deutschem Text übersetzt. */
export class ApiError extends Error {
  status: number
  detail?: string
  constructor(status: number, message: string, detail?: string) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.detail = detail
  }
}

let authToken: string | null = null
/** Vom Auth-Flow (Phase B5/C) gesetzt; hier vorbereitet, damit Endpoints ihn tragen. */
export function setAuthToken(token: string | null): void {
  authToken = token
}
/** Aktueller Access-Token (JWT) im RAM — die AUTORITATIVE, serverseitig signierte
 *  Identitätsquelle. Bewusst KEIN Cache-Rückgriff (anders als /me), damit
 *  sicherheitskritische Entscheidungen nie auf veralteten Daten fußen. */
export function getAuthToken(): string | null {
  return authToken
}

let onUnauthorized: (() => void) | null = null
/** Wird gerufen, wenn eine AUTHENTIFIZIERTE Anfrage (Token gesetzt, kein /auth-
 *  Endpoint) 401 liefert — d. h. die Sitzung ist tot/widerrufen. Der AuthContext
 *  hängt sich hier ein, um zur Anmeldeseite zurückzukehren statt stiller Fehler. */
export function setUnauthorizedHandler(fn: (() => void) | null): void {
  onUnauthorized = fn
}

/** Meldet abgelaufene/widerrufene Sitzungen — aber NICHT fehlgeschlagene Logins
 *  (die /auth-Endpoints liefern 401 als normale Fachantwort). */
function noteAuthStatus(status: number, path: string): void {
  if (status === 401 && authToken && !path.startsWith('/auth')) onUnauthorized?.()
}

interface RequestOptions {
  method?: string
  body?: unknown
  /** Für Protokoll-Start/Complete: Retry-Sicherheit (A3 §6). */
  idempotencyKey?: string
  /** Query-Parameter; undefined-Werte werden weggelassen. */
  query?: Record<string, string | number | undefined>
  /** Zusätzliche Header (Stufe-2.2: App-Auth-Transport „X-Auth-Transport: body"). */
  headers?: Record<string, string>
}

function buildUrl(path: string, query?: RequestOptions['query']): string {
  const url = `${BASE}${path}`
  if (!query) return url
  const params = new URLSearchParams()
  for (const [k, v] of Object.entries(query))
    if (v !== undefined && v !== '') params.set(k, String(v))
  const qs = params.toString()
  return qs ? `${url}?${qs}` : url
}

/**
 * Wartungsfenster überbrücken (deploy/rollout.sh): Während einer Datenbank-Wartung
 * ist die API für einige Sekunden nicht bereit — der Proxy antwortet dann 502/503/504.
 * Statt dem Nutzer sofort einen Fehler zu zeigen, wird kurz erneut versucht; aus
 * seiner Sicht hängt die Seite eine Sekunde, statt kaputtzugehen.
 *
 * Bewusst ENG: Wiederholt wird nur, was nachweislich gefahrlos ist.
 *  - Lesende Anfragen (GET/HEAD) sind seiteneffektfrei.
 *  - Schreibende NUR mit Idempotency-Key — dann erkennt der Server die Wiederholung
 *    und führt sie nicht zweimal aus.
 * Ein POST ohne Idempotency-Key wird NIE wiederholt: der Server könnte ihn bereits
 * ausgeführt haben (Antwort ging nur verloren), und ein zweiter Lauf erzeugte eine
 * doppelte Rechnung oder einen doppelten Termin.
 */
const WIEDERHOLBARE_STATUS = new Set([502, 503, 504])
const WIEDERHOLUNGEN = 3
const WARTE_MS = [300, 900, 1800]

function darfWiederholen(opts: RequestOptions): boolean {
  const methode = (opts.method ?? 'GET').toUpperCase()
  if (methode === 'GET' || methode === 'HEAD') return true
  return Boolean(opts.idempotencyKey)
}

const schlafe = (ms: number) => new Promise<void>((r) => setTimeout(r, ms))

export async function apiFetch<T>(path: string, opts: RequestOptions = {}): Promise<T> {
  const headers: Record<string, string> = {
    Accept: 'application/json',
    'X-Client-Version': CLIENT_VERSION,
  }
  if (opts.body !== undefined) headers['Content-Type'] = 'application/json'
  if (authToken) headers['Authorization'] = `Bearer ${authToken}`
  if (opts.idempotencyKey) headers['Idempotency-Key'] = opts.idempotencyKey
  if (opts.headers) Object.assign(headers, opts.headers)

  let res: Response
  const maxVersuche = darfWiederholen(opts) ? WIEDERHOLUNGEN : 0
  for (let versuch = 0; ; versuch++) {
    try {
      res = await fetch(buildUrl(path, opts.query), {
        method: opts.method ?? 'GET',
        headers,
        body: opts.body !== undefined ? JSON.stringify(opts.body) : undefined,
      })
    } catch (netErr) {
      // Netzwerk-/CORS-Fehler: einheitlich als ApiError, damit die UI EINEN Typ kennt.
      // Die Verbindung kam nicht zustande ⇒ die Anfrage wurde nicht ausgeführt ⇒
      // ein erneuter Versuch ist für die oben zugelassenen Fälle unbedenklich.
      if (versuch < maxVersuche) { await schlafe(WARTE_MS[versuch]); continue }
      throw new ApiError(0, 'Netzwerkfehler – Server nicht erreichbar.',
        netErr instanceof Error ? netErr.message : undefined)
    }
    if (versuch < maxVersuche && WIEDERHOLBARE_STATUS.has(res.status)) {
      await schlafe(WARTE_MS[versuch])
      continue
    }
    break
  }

  noteAuthStatus(res.status, path)
  if (res.status === 204) return undefined as T
  if (res.status === 404) {
    // Vertrag: 404 ist für get()-artige Endpoints ein legitimes „nicht vorhanden".
    // Der Aufrufer entscheidet (manche mappen auf null) — hier als typisierter Fehler.
    // Trägt die Antwort ein RFC-7807-Detail (z. B. WELCHER Datensatz fehlt, oder ein
    // fachliches „… wurde bereits storniert"), bleibt dieses erhalten statt vom
    // Standardtext verdeckt zu werden. apiFetchOrNull prüft weiter nur den Status.
    let detail: string | undefined
    try {
      const problem = await res.json() as { detail?: string }
      detail = problem.detail ?? undefined
    } catch { /* kein problem+json — Standardtext behalten */ }
    throw new ApiError(404, detail ?? 'Nicht gefunden.', detail)
  }

  if (!res.ok) {
    let title = `Fehler ${res.status}`
    let detail: string | undefined
    try {
      const problem = await res.json() as
        { title?: string; detail?: string; errors?: Record<string, string[]> }
      title = problem.title ?? title
      // 422 (ValidationProblem) legt die Feldmeldungen unter `errors` ab, `detail`
      // bleibt leer — die erste konkrete Meldung ist hilfreicher als der Titel.
      detail = problem.detail ?? Object.values(problem.errors ?? {}).flat()[0]
    } catch { /* kein problem+json — Standardtext behalten */ }
    throw new ApiError(res.status, detail ?? title, detail)
  }

  // 200/201 mit Body
  const text = await res.text()
  return parseOkBody<T>(text, res.status)
}

/** Erfolgs-Body als JSON lesen. Ein 2xx mit NICHT-JSON-Körper (Proxy-HTML, leere
 *  Gateway-Antwort) warf bisher ein rohes SyntaxError statt eines ApiError und
 *  brach damit den Vertrag „die UI kennt genau EINEN Fehlertyp". Jetzt wird auch
 *  das ein ApiError. Leerer Body ⇒ undefined (204-artige Endpunkte). */
function parseOkBody<T>(text: string, status: number): T {
  if (!text) return undefined as T
  try {
    return JSON.parse(text) as T
  } catch {
    throw new ApiError(status, 'Unerwartete Antwort vom Server.',
      'Der Antwortkörper war kein gültiges JSON.')
  }
}

/** Binär-Download (PDF, AP 8) mit Bearer-Header. RFC-7807-Fehler werden wie in
 *  apiFetch übersetzt; Erfolg liefert den rohen Blob (application/pdf). */
export async function apiFetchBlob(path: string, opts: RequestOptions = {}): Promise<Blob> {
  const headers: Record<string, string> = {}
  if (authToken) headers['Authorization'] = `Bearer ${authToken}`

  let res: Response
  try {
    res = await fetch(buildUrl(path, opts.query), { method: opts.method ?? 'GET', headers })
  } catch (netErr) {
    throw new ApiError(0, 'Netzwerkfehler – Server nicht erreichbar.',
      netErr instanceof Error ? netErr.message : undefined)
  }

  noteAuthStatus(res.status, path)
  if (!res.ok) {
    let title = `Fehler ${res.status}`
    let detail: string | undefined
    try {
      const problem = await res.json() as
        { title?: string; detail?: string; errors?: Record<string, string[]> }
      title = problem.title ?? title
      // 422 (ValidationProblem) legt die Feldmeldungen unter `errors` ab, `detail`
      // bleibt leer — die erste konkrete Meldung ist hilfreicher als der Titel.
      detail = problem.detail ?? Object.values(problem.errors ?? {}).flat()[0]
    } catch { /* kein problem+json — Standardtext behalten */ }
    throw new ApiError(res.status, detail ?? title, detail)
  }
  return await res.blob()
}

/** Multipart-POST (CSV-Import, §9). Content-Type NICHT setzen — der Browser
 *  setzt die multipart-Boundary selbst. RFC-7807-Fehler wie in apiFetch. */
export async function apiPostForm<T>(path: string, form: FormData): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (authToken) headers['Authorization'] = `Bearer ${authToken}`

  let res: Response
  try {
    res = await fetch(buildUrl(path), { method: 'POST', headers, body: form })
  } catch (netErr) {
    throw new ApiError(0, 'Netzwerkfehler – Server nicht erreichbar.',
      netErr instanceof Error ? netErr.message : undefined)
  }

  noteAuthStatus(res.status, path)
  if (!res.ok) {
    let title = `Fehler ${res.status}`
    let detail: string | undefined
    try {
      const problem = await res.json() as
        { title?: string; detail?: string; errors?: Record<string, string[]> }
      title = problem.title ?? title
      // 422 (ValidationProblem) legt die Feldmeldungen unter `errors` ab, `detail`
      // bleibt leer — die erste konkrete Meldung ist hilfreicher als der Titel.
      detail = problem.detail ?? Object.values(problem.errors ?? {}).flat()[0]
    } catch { /* kein problem+json */ }
    throw new ApiError(res.status, detail ?? title, detail)
  }
  const text = await res.text()
  return parseOkBody<T>(text, res.status)
}

/** Variante, die 404 in null übersetzt (für get()/findDraft()-Verträge). */
export async function apiFetchOrNull<T>(path: string, opts: RequestOptions = {}): Promise<T | null> {
  try {
    return await apiFetch<T>(path, opts)
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return null
    throw e
  }
}
