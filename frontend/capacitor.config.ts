import type { CapacitorConfig } from '@capacitor/cli'

// Stufe-2.1 — Capacitor-Hülle um denselben Web-Core (React/Vite-Build in dist/).
// Android: Stufe 2.1 (ADR-0017). iOS: ADR-0046 (dieselbe Hülle, `cap add ios` läuft
// nur auf einem Mac mit Xcode — siehe docs/IOS-RELEASE.md).
//
// WICHTIG (appId): Die Application-ID ist nach der ERSTEN Play-Veröffentlichung
// dauerhaft — sie lässt sich danach NICHT mehr ändern, ohne eine komplett neue
// App-Eintragung (neue Nutzer, neue Bewertungen, kein Update-Pfad). JETZT, vor
// dem ersten Upload, ist sie frei wählbar. Reverse-Domain deiner echten Domain
// verwenden, falls abweichend.
//
// WICHTIG (Server-URL): Im nativen WebView lädt die App ihre Assets von
// https://localhost — ein relatives „/api/v1" zeigt dann auf die App selbst,
// NICHT auf den Server. Der App-Build MUSS daher mit einer ABSOLUTEN Basis
// gebaut werden:  VITE_API_BASE=https://DEIN-SERVER/api/v1  (siehe ADR-0017,
// Verdrahtung folgt in 2.2). Kein Klartext-HTTP → androidScheme bleibt https.
const config: CapacitorConfig = {
  appId: 'de.wartungsmanager.app',
  appName: 'Wartungsmanager',
  webDir: 'dist',
  android: {
    // Assets über https://localhost ausliefern (Secure-Context: Service Worker,
    // Crypto, IndexedDB aus Stufe 1 funktionieren; kein Klartext nötig).
    allowMixedContent: false,
  },
  ios: {
    // iOS lädt Assets von capacitor://localhost (Secure-Context wie Android; die
    // CORS-Policy „app" im Backend erlaubt beide Origins). Die Insets (Notch/Home-
    // Indicator) trägt das CSS über env(safe-area-inset-*) (ADR-0045), daher überlässt
    // contentInset:'never' die WebView-Ränder der Seite statt sie automatisch zu polstern.
    contentInset: 'never',
  },
}

export default config
