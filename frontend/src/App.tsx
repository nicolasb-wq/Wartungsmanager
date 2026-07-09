// AP 2.3: App-Shell — Sidebar (Desktop) / Bottom-Tabs (Mobil), Dark-Mode-Umschalter.
// Geschützte Routen kommen mit AP 2.1 (Auth); bis dahin ist die Shell offen.
import { NavLink, Route, Routes } from 'react-router-dom'
import { useEffect, useState } from 'react'
import Dashboard from './pages/Dashboard'
import Kunden from './pages/Kunden'
import Aufgaben from './pages/Aufgaben'
import KundenDetail from './pages/KundenDetail'
import Heute from './pages/Heute'
import Protokoll from './pages/Protokoll'
import Verkaufschancen from './pages/Verkaufschancen'

const nav = [
  { to: '/', label: 'Übersicht' },
  { to: '/heute', label: 'Heute' },
  { to: '/kunden', label: 'Kunden' },
  { to: '/aufgaben', label: 'Aufgaben' },
  { to: '/chancen', label: 'Chancen' },
]

export default function App() {
  const [dark, setDark] = useState(
    () => window.matchMedia('(prefers-color-scheme: dark)').matches,
  )
  useEffect(() => {
    document.documentElement.classList.toggle('dark', dark)
  }, [dark])

  const linkStyle = ({ isActive }: { isActive: boolean }) =>
    `block rounded px-3 py-2 text-sm ${
      isActive
        ? 'bg-(--color-accent) text-(--color-accent-ink) font-medium'
        : 'text-(--color-ink-muted) hover:text-(--color-ink)'
    }`

  return (
    <div className="min-h-dvh md:grid md:grid-cols-[13rem_1fr]">
      {/* Sidebar (Desktop) */}
      <aside className="hidden border-r border-(--color-line) bg-(--color-surface-raised) p-3 md:block">
        <div className="mb-6 flex items-center gap-2 px-1">
          <span className="plakette text-(--color-accent)">WM</span>
          <span className="font-semibold">Wartungsmanager</span>
        </div>
        <nav className="space-y-1">
          {nav.map((n) => (
            <NavLink key={n.to} to={n.to} end className={linkStyle}>
              {n.label}
            </NavLink>
          ))}
        </nav>
        <button
          onClick={() => setDark(!dark)}
          className="mt-8 w-full rounded border border-(--color-line) px-3 py-2 text-sm text-(--color-ink-muted) hover:text-(--color-ink)"
        >
          {dark ? 'Helles Design' : 'Dunkles Design'}
        </button>
      </aside>

      <main className="p-4 pb-20 md:p-8 md:pb-8">
        <Routes>
          <Route path="/" element={<Dashboard />} />
          <Route path="/kunden" element={<Kunden />} />
          <Route path="/kunden/:id" element={<KundenDetail />} />
          <Route path="/aufgaben" element={<Aufgaben />} />
          <Route path="/heute" element={<Heute />} />
          <Route path="/protokoll/:protocolId" element={<Protokoll />} />
          <Route path="/chancen" element={<Verkaufschancen />} />
        </Routes>
      </main>

      {/* Bottom-Tabs (Mobil) */}
      <nav className="fixed inset-x-0 bottom-0 flex border-t border-(--color-line) bg-(--color-surface-raised) md:hidden">
        {nav.map((n) => (
          <NavLink
            key={n.to}
            to={n.to}
            end
            className={({ isActive }) =>
              `flex-1 py-3 text-center text-sm ${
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
