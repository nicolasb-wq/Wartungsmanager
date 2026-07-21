// Stufe-2.2 — Plattform-Weiche. Capacitor liefert im nativen WebView (Android/iOS)
// true, im Browser false. Danach entscheidet sich der Auth-Transport: nativ =
// Body + sichere Ablage (kein Cookie-Rückweg zum API-Host), Web = HttpOnly-Cookie.
import { Capacitor } from '@capacitor/core'

export function isNativePlatform(): boolean {
  return Capacitor.isNativePlatform()
}
