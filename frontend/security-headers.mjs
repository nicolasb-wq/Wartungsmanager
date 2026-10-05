// WM-01 — Sicherheits-Header an EINER Stelle (Content-Security-Policy +
// Permissions-Policy). Vorgeschichte: docs/pruefbericht/GO-LIVE.md hatte beide
// als Vorschlag beschrieben, aber bewusst nicht scharfgeschaltet, weil eine
// falsch gesetzte Richtlinie die App unbedienbar macht und in jener Umgebung
// kein Browser-Durchlauf möglich war.
//
// WARUM DIESE DATEI UNTER frontend/ LIEGT (nicht unter deploy/):
// `deploy/Dockerfile.frontend` baut mit `COPY frontend/ ./` — die vite.config.ts
// darf daher NICHTS außerhalb von frontend/ importieren, sonst scheitert der
// Produktions-Image-Build. Caddy kann kein JS lesen, deshalb stehen die Werte
// in `deploy/Caddyfile` ein zweites Mal; gegen Auseinanderlaufen wacht der Test
// `src/lib/__tests__/securityHeaders.test.ts`, der den Caddyfile-Text mit diesen
// Konstanten vergleicht.
//
// WARUM KEIN <meta http-equiv="Content-Security-Policy"> IN index.html:
// Die native Capacitor-Hülle lädt dieselben dist-Dateien lokal (android:
// https://localhost, ios: capacitor://localhost) und ruft die API CROSS-ORIGIN
// über eine absolute VITE_API_BASE. Eine Meta-CSP würde in dist/ mitwandern und
// dort an `connect-src 'self'` jeden API-Aufruf der App abschneiden. Siehe den
// Hinweis in index.html.

/**
 * Die Direktiven einzeln, damit Tests gezielt prüfen können statt auf
 * Zeichenketten-Vergleiche angewiesen zu sein.
 */
export const CSP_DIRECTIVES = Object.freeze({
  // Grundregel: nur eigener Origin. Alles Folgende verengt oder öffnet gezielt.
  'default-src': ["'self'"],
  // Kein <base href>-Hijacking (sonst zeigen alle relativen URLs woandershin).
  'base-uri': ["'self'"],
  // Keine Plugins/<object>/<embed> — die App nutzt keine.
  'object-src': ["'none'"],
  // Keine Rahmen: es gibt kein <iframe> im Code (Grep belegt), und keine
  // fremde Seite darf die App einrahmen (Clickjacking).
  'frame-src': ["'none'"],
  'frame-ancestors': ["'none'"],
  // Formulare nur zum eigenen Origin; die App postet ohnehin per fetch.
  'form-action': ["'self'"],
  // Der eigentliche Schutzwall: kein Inline-Script, kein eval. Belegt machbar,
  // weil index.html nur <script type="module" src="/src/main.tsx"> enthält und
  // der Build daraus gehashte /assets/*.js macht. KEIN 'unsafe-inline',
  // KEIN 'unsafe-eval' — wer das hier hinzufügt, hebt den Schutz auf.
  'script-src': ["'self'"],
  // 'unsafe-inline' ist hier NÖTIG und bewusst in Kauf genommen: 11 Stellen im
  // Code setzen dynamische Geometrie per style={{…}} (Balkenbreiten in Prozent,
  // var(--row-h), minHeight: 60vh). Das sind Style-ATTRIBUTE.
  // Warum nicht das schärfere style-src-attr 'unsafe-inline' + style-src 'self'?
  // Firefox unterstützt style-src-attr nicht und fällt auf style-src zurück —
  // dort wären die Attribute dann blockiert und alle Auslastungsbalken kaputt.
  // Style-Injektion ist zudem ein deutlich schwächerer Vektor als Script-
  // Injektion, und die wird von script-src 'self' abgedeckt.
  'style-src': ["'self'", "'unsafe-inline'"],
  // data: für die Unterschrift (canvas.toDataURL → <img src="data:image/png…">),
  // blob: für Mangel- und Wartungsfotos (Object-URLs aus IndexedDB-Blobs).
  'img-src': ["'self'", 'data:', 'blob:'],
  // Archivo liegt self-hosted als @fontsource im Bundle — kein Google-CDN.
  'font-src': ["'self'"],
  // Im Web-Build ist die API same-origin hinter Caddy ('/api'). ACHTUNG: wer das
  // Web-Bundle mit absoluter VITE_API_BASE baut, muss diesen Origin hier
  // ergänzen, sonst blockiert der Browser jeden API-Aufruf.
  'connect-src': ["'self'"],
  // Service Worker (/sw.js) und Web-App-Manifest. Beide fielen über default-src
  // ohnehin auf 'self' zurück; explizit, weil ältere Safari-Versionen worker-src
  // über child-src auflösten und das sonst still bricht.
  'worker-src': ["'self'"],
  'manifest-src': ["'self'"],
  // ABSICHTLICH NICHT GESETZT: upgrade-insecure-requests. Der Caddyfile erlaubt
  // ausdrücklich WM_DOMAIN=:80 für lokale Tests, und `vite preview` läuft über
  // http://localhost — ein Upgrade auf https würde beides unbenutzbar machen.
  // Gegen sslstrip schützt in Produktion der HSTS-Header.
})

/** Die Permissions-Policy als Paare, aus demselben Grund aufgeschlüsselt. */
export const PERMISSIONS_POLICY_FEATURES = Object.freeze({
  // (self) statt () — GO-LIVE.md begründete () damit, die App brauche keine
  // Kamera, weil Fotos über <input capture> laufen. Das stimmt für getUserMedia
  // (nirgends im Code), aber Chrome auf Android öffnet den capture-Pfad per
  // Kamera-Intent, und ob die Richtlinie dort greift, ist ohne echtes Gerät
  // nicht prüfbar (WM-08 ist extern blockiert). Ein stillschweigend kaputter
  // Foto-Knopf ist der teuerste denkbare Fehler in der Feldarbeit; (self)
  // kostet nichts, weil es nur eigenen Code erlaubt und es kein <iframe> gibt.
  camera: ['self'],
  // (self) statt () — GO-LIVE.md:129 ist hier ÜBERHOLT: seit ADR-0054 gibt es
  // den Diktier-Knopf (Web-Speech-API, SpeechRecognition), zweimal gemountet in
  // pages/Protokoll.tsx (Bemerkung + Mangelbeschreibung). microphone=() würde
  // das Diktat in den Fehlerpfad „Mikrofon-Zugriff wurde abgelehnt" schicken.
  microphone: ['self'],
  // Kein navigator.geolocation im Code (Grep belegt). Die lat/lon am Objekt
  // sind gepflegte Stammdaten, keine Gerätestandortabfrage.
  geolocation: [],
  payment: [],
  usb: [],
})

/** Serialisiert die CSP in die Header-Form. */
export function cspValue() {
  return Object.entries(CSP_DIRECTIVES)
    .map(([k, v]) => `${k} ${v.join(' ')}`)
    .join('; ')
}

/** Serialisiert die Permissions-Policy in die Header-Form. */
export function permissionsPolicyValue() {
  return Object.entries(PERMISSIONS_POLICY_FEATURES)
    .map(([k, v]) => `${k}=(${v.join(' ')})`)
    .join(', ')
}

/**
 * Die Header, die Dev- und Preview-Server senden.
 * `mode: 'report-only'` schickt die CSP als Content-Security-Policy-Report-Only
 * — der Browser meldet Verstöße, blockiert aber nichts. Genau der Prüfweg aus
 * GO-LIVE.md, hier über WM_CSP_MODE=report-only auch nach jeder späteren
 * Frontend-Änderung wiederholbar, bevor man wieder scharfschaltet.
 */
export function securityHeaders(mode = 'enforce') {
  const name = mode === 'report-only'
    ? 'Content-Security-Policy-Report-Only'
    : 'Content-Security-Policy'
  return {
    [name]: cspValue(),
    'Permissions-Policy': permissionsPolicyValue(),
  }
}
