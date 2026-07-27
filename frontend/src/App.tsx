// AP 2.3: App-Shell — Sidebar (Desktop) / Bottom-Tabs (Mobil), Dark-Mode-Umschalter.
// AP 2.1 (C5): Die Shell ist jetzt hinter Auth — ohne Sitzung erscheint die
// Anmeldeseite, mit Sitzung die geschützten Routen (+ Abmelden-Knopf).
// Design-System Schritt 3: verwandte Bereiche unter „Planung" und „Verkauf"
// gruppiert (Sidebar zeigt max. Bereiche, Unterseiten als Tab-Leiste am Seitenkopf,
// SPEC §3). Die Pfade der Unterseiten bleiben unverändert (Lesezeichen/Links gültig).
import { NavLink, Route, Routes, useLocation } from 'react-router-dom'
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
import OffenePosten from './pages/OffenePosten'
import Vertraege from './pages/Vertraege'
import VertragDetail from './pages/VertragDetail'
import RechnungDetail from './pages/RechnungDetail'
import Auswertungen from './pages/Auswertungen'
import Lager from './pages/Lager'
import LagerDetail from './pages/LagerDetail'
import Nachrichten from './pages/Nachrichten'
import {
  Home, CalendarDays, CalendarRange, ClipboardList, Users, Briefcase, FileText,
  Receipt, Wallet, FileSignature, MessageSquare, Package, BarChart3, Settings,
  Moon, Sun, LogOut, MoreHorizontal, type LucideIcon,
} from 'lucide-react'
import { useModalA11y } from './lib/useModalA11y'

// `office` ⇒ nur Büro/Admin, `tech` ⇒ nur Techniker (ADR-0051/0052).
type NavLeaf = { to: string; label: string; office?: boolean; tech?: boolean }
type NavGroup = { label: string; children: NavLeaf[] }
type NavEntry = NavLeaf | NavGroup
const isGroup = (e: NavEntry): e is NavGroup => 'children' in e

// Bereiche der Reihe nach. „Planung" und „Verkauf" bündeln verwandte Seiten; hat eine
// Gruppe für die Rolle nur EIN sichtbares Kind, wird sie zum direkten Eintrag (s. u.),
// damit z. B. Techniker nicht eine Gruppe „Verkauf" mit nur „Chancen" sehen.
const NAV: NavEntry[] = [
  { to: '/', label: 'Übersicht' },
  { to: '/heute', label: 'Heute', tech: true },
  { to: '/kunden', label: 'Kunden' },
  { label: 'Planung', children: [
    { to: '/aufgaben', label: 'Aufgaben' },
    { to: '/plan', label: 'Plan' },
    { to: '/einsatzplan', label: 'Einsatzplan', office: true },
  ] },
  { label: 'Verkauf', children: [
    { to: '/chancen', label: 'Chancen' },
    { to: '/angebote', label: 'Angebote', office: true },
    { to: '/rechnungen', label: 'Rechnungen', office: true },
    { to: '/offene-posten', label: 'Offene Posten', office: true },
    { to: '/vertraege', label: 'Verträge', office: true },
  ] },
  { to: '/nachrichten', label: 'Nachrichten', tech: true },
  { to: '/lager', label: 'Lager', office: true },
  { to: '/auswertungen', label: 'Auswertungen', office: true },
  { to: '/einstellungen', label: 'Einstellungen' },
]

// Icon je Zielpfad (Lucide, 20 px, Strichstärke 1.5 — Design-Regel). Reine Anzeige neben dem
// Textlabel; „nie Icon ohne Text" bleibt gewahrt.
const ICON: Record<string, LucideIcon> = {
  '/': Home, '/heute': CalendarDays, '/kunden': Users, '/aufgaben': ClipboardList,
  '/plan': CalendarRange, '/einsatzplan': CalendarRange, '/chancen': Briefcase,
  '/angebote': FileText, '/rechnungen': Receipt, '/offene-posten': Wallet,
  '/vertraege': FileSignature, '/nachrichten': MessageSquare, '/lager': Package,
  '/auswertungen': BarChart3, '/einstellungen': Settings,
}

// Untere Tab-Leiste (Mobil) — bewusst ROLLENABHÄNGIG (Variante B): der Techniker bekommt die
// Außendienst-Tabs (Heute/Aufgaben/Kunden/Verkauf), Büro/Admin die dispositiven
// (Start/Kunden/Planung/Verkauf) — je 4 + „Mehr" (iOS-HIG: max. 5 Tabs). Selten genutzte Bereiche
// und Dunkelmodus/Abmelden liegen im „Mehr"-Blatt. `match` = Pfad-Präfixe für die Aktiv-Färbung
// (deckt die Gruppen Planung/Verkauf mit ab). Der Server bleibt die Wahrheit — das hier ist nur die
// Sichtbarkeit; ein Techniker, der eine Büro-Route direkt aufruft, wird weiter von `NurBuero`/403 gestoppt.
type Tab = { to: string; label: string; Icon: LucideIcon; end?: boolean; match: string[] }
function primaryTabs(isTech: boolean): Tab[] {
  return isTech
    ? [
        { to: '/heute', label: 'Heute', Icon: CalendarDays, match: ['/heute'] },
        { to: '/aufgaben', label: 'Aufgaben', Icon: ClipboardList, match: ['/aufgaben'] },
        { to: '/kunden', label: 'Kunden', Icon: Users, match: ['/kunden'] },
        { to: '/chancen', label: 'Verkauf', Icon: Briefcase, match: ['/chancen', '/angebote', '/vertraege'] },
      ]
    : [
        { to: '/', label: 'Start', Icon: Home, end: true, match: [] },
        { to: '/kunden', label: 'Kunden', Icon: Users, match: ['/kunden'] },
        { to: '/aufgaben', label: 'Planung', Icon: CalendarDays, match: ['/aufgaben', '/plan', '/einsatzplan'] },
        { to: '/chancen', label: 'Verkauf', Icon: Briefcase, match: ['/chancen', '/angebote', '/rechnungen', '/offene-posten', '/vertraege'] },
      ]
}
const tabCls = (active: boolean) =>
  `flex min-h-11 min-w-0 flex-1 flex-col items-center justify-center gap-0.5 px-0.5 py-1.5 text-center text-xs ${
    active ? 'font-semibold text-(--color-accent)' : 'text-(--color-ink-muted)'}`

// „Mehr"-Blatt (Bottom-Sheet): die nicht als Tab gezeigten Bereiche + Dunkelmodus + Abmelden.
// Modal mit Fokus-Falle/Escape/Fokus-Rückgabe (useModalA11y); Safe-Area unten berücksichtigt.
function MehrBlatt({ items, dark, onDark, onLogout, onClose }: {
  items: { to: string; label: string }[]; dark: boolean
  onDark: () => void; onLogout: () => void; onClose: () => void
}) {
  const ref = useModalA11y<HTMLDivElement>(onClose)
  const row = 'flex w-full min-h-11 items-center gap-3 rounded-lg px-3 py-2.5 text-left text-sm hover:bg-(--color-surface)'
  return (
    <div className="fixed inset-0 z-40 md:hidden">
      <button type="button" aria-label="Menü schließen" onClick={onClose} className="absolute inset-0 bg-black/40" />
      <div ref={ref} role="dialog" aria-modal="true" aria-label="Weitere Bereiche"
        className="absolute inset-x-0 bottom-0 rounded-t-2xl border-t border-(--color-line) bg-(--color-surface-raised) p-2"
        style={{ paddingBottom: 'calc(0.5rem + env(safe-area-inset-bottom))' }}>
        <div className="mx-auto mt-1 mb-2 h-1 w-10 rounded-full bg-(--color-line)" aria-hidden="true" />
        <ul className="space-y-0.5">
          {items.map((it) => {
            const Icon = ICON[it.to] ?? MoreHorizontal
            return (
              <li key={it.to}>
                <NavLink to={it.to} end={it.to === '/'} onClick={onClose}
                  data-testid={`nav-mehr-${it.label.toLowerCase()}`} className={`${row} text-(--color-ink)`}>
                  <Icon size={20} strokeWidth={1.5} aria-hidden="true" />{it.label}
                </NavLink>
              </li>
            )
          })}
          <li aria-hidden="true"><hr className="my-1 border-(--color-line)" /></li>
          <li>
            <button type="button" onClick={onDark} aria-pressed={dark} className={`${row} text-(--color-ink)`}>
              {dark ? <Sun size={20} strokeWidth={1.5} aria-hidden="true" /> : <Moon size={20} strokeWidth={1.5} aria-hidden="true" />}
              {dark ? 'Helles Design' : 'Dunkles Design'}
            </button>
          </li>
          <li>
            <button type="button" onClick={onLogout} data-testid="nav-mehr-abmelden" className={`${row} text-(--color-warn)`}>
              <LogOut size={20} strokeWidth={1.5} aria-hidden="true" />Abmelden
            </button>
          </li>
        </ul>
      </div>
    </div>
  )
}


/** Prüfbefund: Die Rollen wirkten bisher NUR auf die Sichtbarkeit der Menüpunkte. Wer eine
 *  Büro-Route direkt aufrief (Lesezeichen, Tippfehler, geteilter Link), bekam die Seite gerendert
 *  und lief dann in einen 403 der API — also eine technische Fehlermeldung statt einer klaren
 *  Auskunft. Kein Datenleck (der Server hält dicht), aber unsauber. Hier die saubere Sperre.
 *
 *  Bewusst KEIN Redirect: eine stille Umleitung verschleiert, warum die Seite nicht kam. */
function NurBuero({ children }: { children: React.ReactNode }) {
  const { isOffice } = useAuth()
  if (isOffice) return <>{children}</>
  return (
    <section aria-labelledby="kein-zugriff" className="mx-auto max-w-lg py-10 text-center">
      <h1 id="kein-zugriff" className="text-lg font-semibold">Kein Zugriff auf diesen Bereich</h1>
      <p className="mt-2 text-sm text-(--color-ink-muted)">
        Dieser Bereich ist dem Büro vorbehalten. Als Techniker findest du deine Einsätze
        unter „Heute" und „Aufgaben".
      </p>
      <NavLink to="/" className="mt-4 inline-block rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink)">
        Zur Übersicht
      </NavLink>
    </section>
  )
}

/** Auffangroute: ohne sie rendert ein Tippfehler in der URL eine leere Shell ohne Rückmeldung. */
function SeiteNichtGefunden() {
  const { pathname } = useLocation()
  return (
    <section aria-labelledby="nicht-gefunden" className="mx-auto max-w-lg py-10 text-center">
      <h1 id="nicht-gefunden" className="text-lg font-semibold">Diese Seite gibt es nicht</h1>
      <p className="mt-2 text-sm text-(--color-ink-muted)">
        Unter <code className="font-mono">{pathname}</code> ist nichts hinterlegt.
        Vielleicht hat sich die Adresse geändert.
      </p>
      <NavLink to="/" className="mt-4 inline-block rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink)">
        Zur Übersicht
      </NavLink>
    </section>
  )
}

export default function App() {
  const { status, logout, me, isOffice } = useAuth()
  const { pathname } = useLocation()
  const [dark, setDark] = useState(
    () => window.matchMedia('(prefers-color-scheme: dark)').matches,
  )
  const [mehrOffen, setMehrOffen] = useState(false)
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

  // Rollen-Gate + Gruppen-Auflösung: leere Gruppen entfallen, Ein-Kind-Gruppen werden
  // zum direkten Eintrag.
  const isTech = me?.role === 'technician'
  const canSee = (l: NavLeaf) => (!l.office || isOffice) && (!l.tech || isTech)
  const entries: NavEntry[] = []
  for (const e of NAV) {
    if (isGroup(e)) {
      const kids = e.children.filter(canSee)
      if (kids.length === 0) continue
      entries.push(kids.length === 1 ? kids[0] : { label: e.label, children: kids })
    } else if (canSee(e)) {
      entries.push(e)
    }
  }
  const inGroup = (g: NavGroup) =>
    g.children.some((c) => pathname === c.to || pathname.startsWith(c.to + '/'))
  const activeGroup = entries.find((e): e is NavGroup => isGroup(e) && inGroup(e)) ?? null

  const base = 'block rounded px-3 py-2 text-sm'
  const activeCls = 'bg-(--color-accent) text-(--color-accent-ink) font-medium'
  const idleCls = 'text-(--color-ink-muted) hover:text-(--color-ink)'
  const leafStyle = ({ isActive }: { isActive: boolean }) => `${base} ${isActive ? activeCls : idleCls}`

  // Untere Tab-Leiste (Mobil): rollenabhängige Primärtabs + „Mehr". Die restlichen sichtbaren
  // Bereiche (die kein Primärtab abdeckt) landen im „Mehr"-Blatt — automatisch rollen-konsistent,
  // weil sie aus den bereits rollen-gefilterten `entries` abgeleitet werden.
  const tabs = primaryTabs(isTech)
  const coveredByPrimary = (to: string) =>
    tabs.some((t) => t.to === to || t.match.some((m) => to === m || to.startsWith(m + '/')))
  const mehrItems = entries
    .map((e) => ({ to: isGroup(e) ? e.children[0].to : e.to, label: e.label }))
    .filter((it) => !coveredByPrimary(it.to))

  return (
    // Zweitprüfung Etappe 2 (Z-20): `1fr` hat implizit `min-width: auto` — die Spalte wächst also
    // bis zur min-content-Breite ihres Inhalts und schiebt das Layout über den Viewport hinaus.
    // Gemessen: Tablet im Hochformat (820 px) 184 px Überlauf auf „Aufgaben", Handy im Querformat
    // (844 px) 160 px. Die Seite scrollte dort HORIZONTAL — genau der klassische
    // „auf dem Tablet kaputt"-Fehler, den die eigene Design-Regel ausschließt (breite Tabellen
    // scrollen in ihrem eigenen Container, nie das Dokument). Der bestehende responsive-e2e hat es
    // nicht gefunden, weil er nur die Übersicht prüft; die breiten Tabellenseiten waren nie in
    // einer schmalen Sidebar-Ansicht gemessen worden. `minmax(0,1fr)` erlaubt der Spalte, unter
    // min-content zu schrumpfen — dann greift das `overflow-x-auto` der Tabellen-Container.
    <div className="min-h-dvh md:grid md:grid-cols-[13rem_minmax(0,1fr)]">
      {/* Skip-Link (A11y): erste Tab-Station, springt an den Hauptinhalt. */}
      <a href="#hauptinhalt" className="skip-link">Zum Inhalt springen</a>
      {/* Sidebar (Desktop) */}
      <aside className="shell-sidebar hidden border-r border-(--color-line) bg-(--color-surface-raised) p-3 md:block">
        <div className="mb-6 flex items-center gap-2 px-1">
          <span className="plakette text-(--color-accent)" aria-hidden="true">WM</span>
          <span className="font-semibold">Wartungsmanager</span>
        </div>
        <nav className="space-y-1" aria-label="Hauptnavigation">
          {entries.map((e) => isGroup(e) ? (
            // Gruppe: führt auf die erste Unterseite; aktiv, wenn eine Unterseite offen ist.
            <NavLink key={e.label} to={e.children[0].to}
              className={`${base} ${activeGroup === e ? activeCls : idleCls}`}>
              {e.label}
            </NavLink>
          ) : (
            <NavLink key={e.to} to={e.to} end className={leafStyle}>
              {e.label}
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
        {/* Zweite Ebene: Unterseiten der aktiven Gruppe als Tab-Leiste (SPEC §3). */}
        {activeGroup && (
          <nav aria-label={`${activeGroup.label} — Unterbereiche`}
            className="mb-4 flex gap-1 overflow-x-auto border-b border-(--color-line)">
            {activeGroup.children.map((c) => (
              <NavLink key={c.to} to={c.to}
                className={({ isActive }) =>
                  `-mb-px whitespace-nowrap border-b-2 px-3 py-2 text-sm ${
                    isActive
                      ? 'border-(--color-accent) font-medium text-(--color-ink)'
                      : 'border-transparent text-(--color-ink-muted) hover:text-(--color-ink)'
                  }`}>
                {c.label}
              </NavLink>
            ))}
          </nav>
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
          <Route path="techniker" element={<NurBuero><Techniker /></NurBuero>} />
          <Route path="einsatzplan" element={<NurBuero><Einsatzplan /></NurBuero>} />
          <Route path="angebote" element={<NurBuero><Angebote /></NurBuero>} />
          <Route path="angebote/:id" element={<NurBuero><AngebotDetail /></NurBuero>} />
          <Route path="rechnungen" element={<NurBuero><Rechnungen /></NurBuero>} />
          <Route path="rechnungen/:id" element={<NurBuero><RechnungDetail /></NurBuero>} />
          <Route path="offene-posten" element={<NurBuero><OffenePosten /></NurBuero>} />
          <Route path="vertraege" element={<NurBuero><Vertraege /></NurBuero>} />
          <Route path="vertraege/:id" element={<NurBuero><VertragDetail /></NurBuero>} />
          <Route path="auswertungen" element={<NurBuero><Auswertungen /></NurBuero>} />
          <Route path="lager" element={<NurBuero><Lager /></NurBuero>} />
          <Route path="lager/:id" element={<NurBuero><LagerDetail /></NurBuero>} />
          <Route path="nachrichten" element={<Nachrichten />} />
          <Route path="heute" element={<Heute />} />
          <Route path="protokoll/:protocolId" element={<Protokoll />} />
          <Route path="chancen" element={<Verkaufschancen />} />
          <Route path="einstellungen" element={<Einstellungen />} />
          {/* Prüfbefund: Es gab KEINE Catch-all-Route — ein Tippfehler in der URL
              rendert sonst eine leere Shell ohne jede Rückmeldung. */}
          <Route path="*" element={<SeiteNichtGefunden />} />
        </Routes>
      </main>

      {/* Bottom-Tabs (Mobil) — rollenabhängige Primärtabs (Icon + Text) + „Mehr". Bleibt fixiert;
          Unterseiten einer Gruppe (Planung/Verkauf) erreichbar über die Tab-Leiste oben.
          Touch-Ziel min-h-11 = 44 px (Apple HIG / Android), min-w-0 erlaubt schmales Umbrechen. */}
      <nav aria-label="Hauptnavigation (mobil)"
        className="shell-tabs fixed inset-x-0 bottom-0 z-30 flex border-t border-(--color-line) bg-(--color-surface-raised) md:hidden">
        {tabs.map((t) => {
          const active = t.end ? pathname === '/' : t.match.some((m) => pathname === m || pathname.startsWith(m + '/'))
          const Icon = t.Icon
          return (
            <NavLink key={t.to} to={t.to} end={t.end} data-testid={`nav-tab-${t.label.toLowerCase()}`}
              aria-current={active ? 'page' : undefined} className={tabCls(active)}>
              <Icon size={20} strokeWidth={1.5} aria-hidden="true" />
              <span>{t.label}</span>
            </NavLink>
          )
        })}
        <button type="button" onClick={() => setMehrOffen(true)}
          aria-haspopup="dialog" aria-expanded={mehrOffen} data-testid="nav-tab-mehr"
          className={tabCls(false)}>
          <MoreHorizontal size={20} strokeWidth={1.5} aria-hidden="true" />
          <span>Mehr</span>
        </button>
      </nav>

      {mehrOffen && (
        <MehrBlatt items={mehrItems} dark={dark}
          onDark={() => setDark(!dark)}
          onLogout={() => { setMehrOffen(false); void logout() }}
          onClose={() => setMehrOffen(false)} />
      )}
    </div>
  )
}
