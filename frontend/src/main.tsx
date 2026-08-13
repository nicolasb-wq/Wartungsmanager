import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Route, Routes } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
// Marken-Headline Archivo (Design-Phase 0) — self-hosted via @fontsource (kein Google-CDN,
// DSGVO-/Offline-sicher). Nur die für Überschriften genutzten Schnitte laden.
import '@fontsource/archivo/600.css'
import '@fontsource/archivo/700.css'
import '@fontsource/archivo/800.css'
import './index.css'
import App from './App'
import TerminVerschieben from './pages/TerminVerschieben'
import { AuthProvider } from './auth/AuthContext'
import { ErrorBoundary } from './components/ErrorBoundary'
import { startProtocolAutoSync } from './api/offline'
import { isNativePlatform, nativeApiBaseWarning } from './api/platform'

// Offline-Outbox app-weit synchronisieren (Reconnect + periodisch), auch wenn der
// Nutzer die Protokoll-Seite verlassen hat.
startProtocolAutoSync()

// Stufe-2.3: Früh und laut warnen, falls die native App mit relativer API-Basis
// gebaut wurde (zeigt sonst auf https://localhost statt auf den Server).
const apiBaseWarning = nativeApiBaseWarning(isNativePlatform(), import.meta.env.VITE_API_BASE)
if (apiBaseWarning) console.error('[wm]', apiBaseWarning)

const queryClient = new QueryClient()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ErrorBoundary>
      <QueryClientProvider client={queryClient}>
        <BrowserRouter>
          {/* ADR-0049: die login-lose Verschiebe-Seite liegt VOR dem Auth-Gate —
              der Kunde hat keine Sitzung. Alles andere ist die geschützte App
              (AuthProvider bootet erst hier, kein Auth-Call auf /termin/*). */}
          <Routes>
            <Route path="/termin/:token" element={<TerminVerschieben />} />
            <Route
              path="/*"
              element={
                <AuthProvider>
                  <App />
                </AuthProvider>
              }
            />
          </Routes>
        </BrowserRouter>
      </QueryClientProvider>
    </ErrorBoundary>
  </StrictMode>,
)

// PWA-Fundament (Stufe 1): Service Worker NUR im Produktions-Build registrieren —
// im Vite-Dev würde er HMR/Caching stören. Kein erzwungener Reload: der SW nimmt
// beim nächsten Laden die neue Version, damit ein Monteur nicht mitten in der
// Protokoll-Erfassung neu geladen wird (Datenverlust-Schutz).
if (import.meta.env.PROD && 'serviceWorker' in navigator) {
  window.addEventListener('load', () => {
    void navigator.serviceWorker.register('/sw.js').catch((err) => {
      console.warn('Service-Worker-Registrierung fehlgeschlagen:', err)
    })
  })
}
