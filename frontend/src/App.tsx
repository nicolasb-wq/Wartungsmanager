// AP 2.3: App-Shell — Sidebar (Desktop) / Bottom-Tabs (Mobil), Dark-Mode-Umschalter.
// AP 2.1 (C5): Die Shell ist jetzt hinter Auth — ohne Sitzung erscheint die
// Anmeldeseite, mit Sitzung die geschützten Routen (+ Abmelden-Knopf).
import { NavLink, Route, Routes } from 'react-router-dom'
import { useEffect, useState } from 'react'
import { useAuth } from './auth/AuthContext'
import { useOfflineStatus } from './api/offline'
import Anmelden from './pages/Anmelden'
import Dashboard from './pages/Dashboard'
import Kunden from './pages/Kunden'
import Aufgaben from './pages/Aufgaben'
import Plan from './pages/Plan'
import KundenDetail from './pages/KundenDetail'
import Heute from './pages/Heute'
import Protokoll from './pages/Protokoll'
import Verkaufschancen from './pages/Verkaufschancen'
import Einstellungen from './pages/Einstellungen'
import Techniker from './pages/Techniker'
import Einsatzplan from './pages/Einsatzplan'
import Angebote from './pages/Angebote'
import AngebotDetail from './pages/AngebotDetail'
import Rechnungen from './pages/Rechnungen'
import RechnungDetail from './pages/RechnungDetail'
import Auswertungen from './pages/Auswertungen'
import Lager from './pages/Lager'
import LagerDetail from './pages/LagerDetail'
import Nachrichten from './pages/Nachrichten'

// `office` ⇒ nur Büro/Admin (Techniker-Übersicht), `tech` ⇒ nur Techniker
// (eigener Nachrichten-Verlauf) — ADR-0051/0052.
const nav: { to: string; label: string; office?: boolean; tech?: boolean }[] = [
  { to: '/', label: 'Übersicht' },
  { to: '/heute', label: 'Heute' },
  { to: '/kunden', label: 'Kunden' },
  { to: '/aufgaben', label: 'Aufgaben' },
  { to: '/plan', label: 'Plan' },
  { to: '/techniker', label: 'Techniker', office: true },
  { to: '/einsatzplan', label: 'Einsatzplan', office: true },
  { to: '/nachrichten', label: 'Nachrichten', tech: true },
  { to: '/chancen', label: 'Chancen' },
  { to: '/angebote', label: 'Angebote', office: true },
  { to: '/rechnungen', label: 'Rechnungen', office: true },
  { to: '/lager', label: 'Lager', office: true },
  { to: '/auswertungen', label: 'Auswertungen', office: true },
  { to: '/einstellungen', label: 'Einstellungen' },
]

export default function App() {
  const { status, logout, me, isOffice } = useAuth()
  const [dark, setDark] = useState(
    () => window.matchMedia('(prefers-color-scheme: dark)').matches,
  )
  useEffect(() => {
    document.documentElement.classList.toggle('dark', dark)
  }, [dark])
  // Aggregierter Offline-/Sync-Zustand für den app-weiten Indikator (ADR-0039).
  // MUSS vor den frühen Returns stehen (Regeln der Hooks).
  const offline = useOfflineStatus()

  // Auth-Gate: solange die Sitzung geprüft wird, ein schlichter Ladezustand;
  // ohne Sitzung die Anmeldeseite; erst mit Sitzung die geschützte Shell.
  if (status === 'loading')
    return <div role="status" className="flex min-h-dvh items-center justify-center text-(--color-ink-muted)">Lädt …</div>
  if (status === 'anonymous')
    return <Anmelden />

  // Rollen-Gate: office-Einträge nur Büro/Admin, tech-Einträge nur Techniker.
  const isTech = me?.role === 'technician'
  const visibleNav = nav.filter((n) => (!n.office || isOffice) && (!n.tech || isTech))

  const linkStyle = ({ isActive }: { isActive: boolean }) =>
    `block rounded px-3 py-2 text-sm ${
      isActive
        ? 'bg-(--color-accent) text-(--color-accent-ink) font-medium'
        : 'text-(--color-ink-muted) hover:text-(--color-ink)'
    }`

  return (
    <div className="min-h-dvh md:grid md:grid-cols-[13rem_1fr]">
      {/* Skip-Link (A11y): erste Tab-Station, springt an den Hauptinhalt. */}
      <a href="#hauptinhalt" className="skip-link">Zum Inhalt springen</a>
      {/* Sidebar (Desktop) */}
      <aside className="shell-sidebar hidden border-r border-(--color-line) bg-(--color-surface-raised) p-3 md:block">
        <div className="mb-6 flex items-center gap-2 px-1">
          <span className="plakette text-(--color-accent)" aria-hidden="true">WM</span>
          <span className="font-semibold">Wartungsmanager</span>
        </div>
        <nav className="space-y-1" aria-label="Hauptnavigation">
          {visibleNav.map((n) => (
            <NavLink key={n.to} to={n.to} end className={linkStyle}>
              {n.label}
            </NavLink>
          ))}
        </nav>
        <button
          onClick={() => setDark(!dark)}
          aria-pressed={dark}
          className="mt-8 w-full rounded border border-(--color-line) px-3 py-2 text-sm text-(--color-ink-muted) hover:text-(--color-ink)"
        >
          {dark ? 'Helles Design' : 'Dunkles Design'}
        </button>
        <button
          onClick={() => void logout()}
          className="mt-2 w-full rounded border border-(--color-line) px-3 py-2 text-sm text-(--color-ink-muted) hover:text-(--color-ink)"
        >
          Abmelden
        </button>
      </aside>

      <main id="hauptinhalt" tabIndex={-1} className="shell-main p-4 pb-20 md:p-8 md:pb-8 focus:outline-none">
        {offline.text && (
          <div role="status"
            className={`mb-4 rounded-lg border px-3 py-2 text-sm bg-(--color-surface-raised) ${
              offline.online ? 'border-(--color-accent)' : 'border-(--color-warn)'}`}>
            <span aria-hidden="true">{offline.online ? '↑ ' : '📴 '}</span>{offline.text}
          </div>
        )}
        {me?.externalMailTestMode && (
          <div role="status"
            className="mb-4 rounded-lg border border-(--color-warn) bg-(--color-surface-raised) px-4 py-2 text-sm">
            <span className="font-semibold text-(--color-warn)">Testmodus aktiv.</span>{' '}
            <span className="text-(--color-ink-muted)">
              Erinnerungs-E-Mails gehen an die Betriebsadresse, nicht an Kunden. Zum
              Scharfschalten unter „Einstellungen → Versand" deaktivieren.
            </span>
          </div>
        )}
        {/* Relative Pfade: diese <Routes> sind Nachfahren der /*-Route in main.tsx
            (login-lose /termin/:token liegt davor). Absolute Pfade wären hier
            unter dem Splat-Parent ungültig. Die NavLinks bleiben absolut. */}
        <Routes>
          <Route index element={<Dashboard />} />
          <Route path="kunden" element={<Kunden />} />
          <Route path="kunden/:id" element={<KundenDetail />} />
          <Route path="aufgaben" element={<Aufgaben />} />
          <Route path="plan" element={<Plan />} />
          <Route path="techniker" element={<Techniker />} />
          <Route path="einsatzplan" element={<Einsatzplan />} />
          <Route path="angebote" element={<Angebote />} />
          <Route path="angebote/:id" element={<AngebotDetail />} />
          <Route path="rechnungen" element={<Rechnungen />} />
          <Route path="rechnungen/:id" element={<RechnungDetail />} />
          <Route path="auswertungen" element={<Auswertungen />} />
          <Route path="lager" element={<Lager />} />
          <Route path="lager/:id" element={<LagerDetail />} />
          <Route path="nachrichten" element={<Nachrichten />} />
          <Route path="heute" element={<Heute />} />
          <Route path="protokoll/:protocolId" element={<Protokoll />} />
          <Route path="chancen" element={<Verkaufschancen />} />
          <Route path="einstellungen" element={<Einstellungen />} />
        </Routes>
      </main>

      {/* Bottom-Tabs (Mobil) */}
      <nav aria-label="Hauptnavigation (mobil)"
        className="shell-tabs fixed inset-x-0 bottom-0 flex border-t border-(--color-line) bg-(--color-surface-raised) md:hidden">
        {visibleNav.map((n) => (
          <NavLink
            key={n.to}
            to={n.to}
            end
            className={({ isActive }) =>
              // min-w-0: Tabs dürfen unter ihre Wortbreite schrumpfen (Text bricht um),
              // sonst überliefe die Leiste bei vielen Einträgen horizontal (ADR-0051).
              `min-w-0 flex-1 px-0.5 py-3 text-center text-xs ${
                isActive ? 'font-semibold text-(--color-accent)' : 'text-(--color-ink-muted)'
              }`
            }
          >
            {n.label}
          </NavLink>
        ))}
      </nav>
    </div>
  )
}
