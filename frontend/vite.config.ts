import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
// WM-01: Sicherheits-Header aus EINER Quelle (siehe security-headers.mjs).
// Dev- und Preview-Server senden dieselbe CSP, die Caddy in Produktion setzt —
// damit laufen ALLE Browser-E2E-Szenarien unter der echten Richtlinie und ein
// CSP-Verstoss faellt im Test auf, nicht erst beim Kunden.
// WM_CSP_MODE=report-only schaltet auf Content-Security-Policy-Report-Only.
import { securityHeaders } from './security-headers.mjs'

const headers = securityHeaders(process.env.WM_CSP_MODE === 'report-only' ? 'report-only' : 'enforce')

// AP 0.2: Dev-Proxy statt CORS-Freischaltung (Stolperfallen-Hinweis im Plan)
export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    headers,
    proxy: {
      '/health': 'http://localhost:5000',
      '/api': 'http://localhost:5000',
    },
  },
  // Gleicher Proxy für `vite preview` (PROD-Build lokal, inkl. Service Worker) —
  // damit der Web-Offline-Reload-E2E gegen die echte API laufen kann.
  preview: {
    headers,
    proxy: {
      '/health': 'http://localhost:5000',
      '/api': 'http://localhost:5000',
    },
  },
})
