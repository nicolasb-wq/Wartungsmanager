// Stufe-2.2 — Plattform-Weiche. Capacitor liefert im nativen WebView (Android/iOS)
// true, im Browser false. Danach entscheidet sich der Auth-Transport: nativ =
// Body + sichere Ablage (kein Cookie-Rückweg zum API-Host), Web = HttpOnly-Cookie.
import { Capacitor } from '@capacitor/core'

export function isNativePlatform(): boolean {
  return Capacitor.isNativePlatform()
}

/**
 * Stufe-2.3 — Fehlkonfigurations-Wächter. Im nativen WebView lädt die App ihre
 * Assets von https://localhost; ein relatives „/api/v1" zeigt dann auf die App
 * selbst, nicht auf den Server. Der App-Build MUSS mit einer ABSOLUTEN Basis
 * gebaut werden (VITE_API_BASE=https://SERVER/api/v1). Liefert einen Klartext-
 * Hinweis, wenn das fehlt — sonst null. Rein (testbar), kein Seiteneffekt.
 */
export function nativeApiBaseWarning(isNative: boolean, base: string | undefined): string | null {
  if (!isNative) return null
  if (!base || base.startsWith('/'))
    return 'Native App braucht eine ABSOLUTE VITE_API_BASE (z. B. https://SERVER/api/v1) — '
      + `sonst zeigt „${base ?? '(nicht gesetzt)'}" auf https://localhost statt auf den Server.`
  // Refresh-Token reisen in der App im Klartext-Body — die Basis MUSS TLS sein.
  if (base.startsWith('http://'))
    return `Native App: VITE_API_BASE „${base}" ist KLARTEXT (http://). Der Refresh-Token `
      + 'reist im Body — das muss https:// sein, sonst ist die Sitzung abhörbar.'
  return null
}
