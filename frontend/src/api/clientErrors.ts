// FE-L15: Client-Render-Fehler (aus dem ErrorBoundary) best-effort an den Server melden,
// damit Abstürze auf Feldgeräten diagnostizierbar werden. Der Endpunkt ist anonym und
// rate-limitiert (Program.cs, „clienterr-ip"); der Server LOGGT nur, speichert nichts.
//
// Bewusst OHNE den normalen HTTP-Client: das Melden eines Absturzes darf nicht selbst an
// Auth/Interceptoren scheitern, und die Telemetrie darf NIE eine Ausnahme in den Boundary
// zurückwerfen.
const BASE = (import.meta.env.VITE_API_BASE as string | undefined) ?? '/api/v1'
const APP_VERSION = (import.meta.env.VITE_APP_VERSION as string | undefined) ?? 'dev'

export function reportClientError(error: unknown, componentStack: string | null): void {
  try {
    const err = error as { message?: string; stack?: string } | null
    const body = JSON.stringify({
      message: err?.message ?? String(error),
      stack: err?.stack ?? null,
      componentStack: componentStack ?? null,
      url: typeof location !== 'undefined' ? location.href : null,
      appVersion: APP_VERSION,
    })
    if (typeof fetch === 'undefined') return
    // keepalive: die Meldung überlebt auch einen unmittelbar folgenden Reload.
    void fetch(`${BASE}/client-errors`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body,
      keepalive: true,
    }).catch(() => { /* Telemetrie ist best-effort */ })
  } catch {
    /* niemals den Boundary stören */
  }
}
