import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
// WM-01: Sicherheits-Header aus EINER Quelle (siehe security-headers.mjs).
//
// PREVIEW bekommt die Richtlinie SCHARF: `vite preview` liefert denselben
// Build wie Produktion, dort laufen die Browser-E2E also unter exakt der CSP,
// die Caddy spaeter sendet.
//
// DER DEV-SERVER BEKOMMT SIE ABSICHTLICH NICHT. Belegt durch einen Lauf:
// @vitejs/plugin-react spritzt im Dev-Betrieb den React-Refresh-Preamble als
// INLINE-<script> in die HTML. Unter `script-src 'self'` lehnt der Browser das
// ab ("Refused to execute inline script") und die App bootet gar nicht — 28 von
// 33 E2E-Szenarien fielen daran aus. Dieses Inline-Script existiert im
// Produktions-Bundle NICHT (vite build emittiert nur gehashte externe Module,
// weshalb alle Preview-Profile gruen blieben). Die Alternative waere
// 'unsafe-inline' bei script-src in der GETEILTEN Richtlinie gewesen — das
// haette den Schutz in Produktion aufgehoben, um ein Werkzeug gluecklich zu
// machen, das nie ausgeliefert wird. Deshalb: dev ohne, Produktion scharf.
//
// WM_CSP_MODE setzt es bewusst ausser Kraft:
//   report-only → beide Server senden Content-Security-Policy-Report-Only
//                 (Erkundungslauf; im Dev-Betrieb ist der Vite-Preamble-Verstoss
//                 dann erwartbar und erklaerbar)
//   enforce     → auch der Dev-Server schaltet scharf (zum Nachstellen des Falls)
import { securityHeaders } from './security-headers.mjs'

const cspModus = process.env.WM_CSP_MODE
const previewHeaders = securityHeaders(cspModus === 'report-only' ? 'report-only' : 'enforce')
// Im Dev-Betrieb nur, wenn ausdruecklich angefordert (siehe Begruendung oben).
const devHeaders = cspModus ? securityHeaders(cspModus === 'report-only' ? 'report-only' : 'enforce') : {}

// AP 0.2: Dev-Proxy statt CORS-Freischaltung (Stolperfallen-Hinweis im Plan)
export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    headers: devHeaders,
    proxy: {
      '/health': 'http://localhost:5000',
      '/api': 'http://localhost:5000',
    },
  },
  // Gleicher Proxy für `vite preview` (PROD-Build lokal, inkl. Service Worker) —
  // damit der Web-Offline-Reload-E2E gegen die echte API laufen kann.
  preview: {
    headers: previewHeaders,
    proxy: {
      '/health': 'http://localhost:5000',
      '/api': 'http://localhost:5000',
    },
  },
})
