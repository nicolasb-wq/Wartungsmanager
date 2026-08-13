// AP 2.3: App-Shell — Sidebar (Desktop) / Bottom-Tabs (Mobil), Dark-Mode-Umschalter.
// AP 2.1 (C5): Die Shell ist jetzt hinter Auth — ohne Sitzung erscheint die
// Anmeldeseite, mit Sitzung die geschützten Routen (+ Abmelden-Knopf).
// Design-System Schritt 3: verwandte Bereiche unter „Planung" und „Verkauf"
// gruppiert (Sidebar zeigt max. Bereiche, Unterseiten als Tab-Leiste am Seitenkopf,
// SPEC §3). Die Pfade der Unterseiten bleiben unverändert (Lesezeichen/Links gültig).
import { NavLink, Route, Routes, useLocation, useNavigate } from 'react-router-dom'
import { useEffect, useMemo, useState, type ReactNode } from 'react'
import {
  Search, Home, Users, ClipboardList, CalendarDays, FileText, Receipt, FileSignature,
  Package, BarChart3, Settings, Moon, Sun, LogOut, Plus, MessageSquare,
} from 'lucide-react'
import { CommandPalette, type Command } from './ui/CommandPalette'
import { ROLE_LABEL } from './lib/roles'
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
import UiPreview from './pages/UiPreview'
import KundePortal from './pages/KundePortal'

// `office` ⇒ Tagesgeschäft (Admin/GF/Disponent/Büro), `bill` ⇒ nur Verkauf/Faktura
// (Admin/GF/Büro, Disponent ausgenommen), `tech` ⇒ nur Monteur (ADR-0051/0052).
type NavLeaf = { to: string; label: string; office?: boolean; bill?: boolean; tech?: boolean }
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
    { to: '/angebote', label: 'Angebote', bill: true },
    { to: '/rechnungen', label: 'Rechnungen', bill: true },
    { to: '/offene-posten', label: 'Offene Posten', bill: true },
    { to: '/vertraege', label: 'Verträge', bill: true },
  ] },
  { to: '/nachrichten', label: 'Nachrichten', tech: true },
  { to: '/lager', label: 'Lager', office: true },
  { to: '/auswertungen', label: 'Auswertungen', office: true },
  { to: '/einstellungen', label: 'Einstellungen' },
]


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

/** Verkauf/Faktura (Angebote, Rechnungen, Verträge): nur Abrechnungs-Rollen (Admin, GF,
 *  Büro). Der Disponent plant, fakturiert aber nicht — spiegelt die Backend-Policy „billing".
 *  Wie NurBuero: klare Auskunft statt stiller Umleitung oder rohem 403. */
function NurAbrechnung({ children }: { children: React.ReactNode }) {
  const { canBill } = useAuth()
  if (canBill) return <>{children}</>
  return (
    <section aria-labelledby="kein-zugriff-faktura" className="mx-auto max-w-lg py-10 text-center">
      <h1 id="kein-zugriff-faktura" className="text-lg font-semibold">Kein Zugriff auf Verkauf &amp; Faktura</h1>
      <p className="mt-2 text-sm text-(--color-ink-muted)">
        Angebote, Rechnungen und Verträge sind der Geschäftsführung und dem Büro vorbehalten.
        Planung und Disposition findest du unter „Aufgaben" und „Plan".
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
  const { status, logout, me, isOffice, canBill } = useAuth()
  const { pathname } = useLocation()
  const [dark, setDark] = useState(
    () => window.matchMedia('(prefers-color-scheme: dark)').matches,
  )
  const [paletteOpen, setPaletteOpen] = useState(false)
  const navigate = useNavigate()
  useEffect(() => {
    document.documentElement.classList.toggle('dark', dark)
  }, [dark])

  // Command Palette global öffnen: ⌘K / Strg+K überall; „/" nur wenn kein Eingabefeld fokussiert
  // ist und kein Dialog offen (ui-design.md-Tastaturregel). MUSS vor den frühen Returns stehen.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); setPaletteOpen((o) => !o); return }
      const el = document.activeElement
      const typing = el instanceof HTMLElement && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA' || el.tagName === 'SELECT' || el.isContentEditable)
      const dialogOpen = !!document.querySelector('[role="dialog"]')
      if (e.key === '/' && !typing && !dialogOpen) { e.preventDefault(); setPaletteOpen(true) }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])

  // Kommandos der Palette — rollengefiltert (nur erlaubte Ziele/Aktionen). „Springen zu" = Navigation,
  // „Aktionen" = Schnellaktionen. v1 ohne Datensuche (Kunde/Anlage/Seriennummer folgt mit Such-Endpoint).
  const isTechRole = me?.role === 'technician'
  const paletteCommands = useMemo<Command[]>(() => {
    const office = isOffice
    const bill = canBill
    const jump = (id: string, label: string, to: string, icon: ReactNode, keywords?: string): Command =>
      ({ id, label, group: 'Springen zu', icon, keywords, run: () => navigate(to) })
    const action = (id: string, label: string, run: () => void, icon: ReactNode, keywords?: string): Command =>
      ({ id, label, group: 'Aktionen', icon, keywords, run })

    const cmds: Command[] = []
    // Aktionen (rollenabhängig)
    if (office) cmds.push(action('neu-kunde', 'Neuer Kunde', () => navigate('/kunden'), <Plus size={18} />, 'anlegen crm'))
    cmds.push(action('neu-aufgabe', 'Zu den Aufgaben', () => navigate('/aufgaben'), <ClipboardList size={18} />, 'auftrag wartung'))
    if (bill) cmds.push(action('neu-rechnung', 'Zu den Rechnungen', () => navigate('/rechnungen'), <Receipt size={18} />, 'faktura'))
    cmds.push(action('dark', dark ? 'Helles Design' : 'Dunkles Design', () => setDark((d) => !d), dark ? <Sun size={18} /> : <Moon size={18} />, 'theme farbmodus'))
    cmds.push(action('logout', 'Abmelden', () => void logout(), <LogOut size={18} />, 'ausloggen'))

    // Springen zu (Navigation)
    cmds.push(jump('go-home', 'Übersicht', '/', <Home size={18} />, 'dashboard start'))
    if (isTechRole) cmds.push(jump('go-heute', 'Heute', '/heute', <CalendarDays size={18} />, 'einsätze'))
    cmds.push(jump('go-kunden', 'Kunden', '/kunden', <Users size={18} />, 'crm'))
    cmds.push(jump('go-aufgaben', 'Aufgaben', '/aufgaben', <ClipboardList size={18} />, 'planung wartung'))
    cmds.push(jump('go-plan', 'Plan', '/plan', <CalendarDays size={18} />, 'kalender'))
    cmds.push(jump('go-chancen', 'Chancen', '/chancen', <FileText size={18} />, 'verkauf'))
    if (bill) cmds.push(jump('go-angebote', 'Angebote', '/angebote', <FileText size={18} />, 'verkauf'))
    if (bill) cmds.push(jump('go-rechnungen', 'Rechnungen', '/rechnungen', <Receipt size={18} />, 'faktura'))
    if (bill) cmds.push(jump('go-vertraege', 'Verträge', '/vertraege', <FileSignature size={18} />, 'wartungsvertrag'))
    if (office) cmds.push(jump('go-lager', 'Lager', '/lager', <Package size={18} />, 'material'))
    if (office) cmds.push(jump('go-auswertungen', 'Auswertungen', '/auswertungen', <BarChart3 size={18} />, 'reports statistik'))
    if (isTechRole) cmds.push(jump('go-nachrichten', 'Nachrichten', '/nachrichten', <MessageSquare size={18} />))
    cmds.push(jump('go-einstellungen', 'Einstellungen', '/einstellungen', <Settings size={18} />, 'profil'))
    return cmds
  }, [isOffice, canBill, isTechRole, navigate, dark, logout])
  // Aggregierter Offline-/Sync-Zustand für den app-weiten Indikator (ADR-0039).
  // MUSS vor den frühen Returns stehen (Regeln der Hooks).
  const offline = useOfflineStatus()

  // Auth-Gate: solange die Sitzung geprüft wird, ein schlichter Ladezustand;
  // ohne Sitzung die Anmeldeseite; erst mit Sitzung die geschützte Shell.
  if (status === 'loading')
    return <div role="status" className="flex min-h-dvh items-center justify-center text-(--color-ink-muted)">Lädt …</div>
  if (status === 'anonymous')
    return <Anmelden />

  // Rollen-Etappe B: Die Rolle Kunde bekommt eine EIGENE, schmale Oberfläche (Portal) —
  // nicht die Büro-Shell. Der Server begrenzt die Daten zusätzlich hart auf den eigenen Kunden.
  if (me?.role === 'kunde')
    return <KundePortal />

  // Rollen-Gate + Gruppen-Auflösung: leere Gruppen entfallen, Ein-Kind-Gruppen werden
  // zum direkten Eintrag.
  const isTech = me?.role === 'technician'
  const canSee = (l: NavLeaf) => (!l.office || isOffice) && (!l.bill || canBill) && (!l.tech || isTech)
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

  // Navigationsschiene (Design-Phase 1): immer dunkel. Aktiver Eintrag = Petrol-Pille,
  // Ruhe-/Hover-Zustände über die --nav-*-Tokens (nur dort, nicht in --color-*).
  const base = 'block rounded-(--radius-md) px-3 py-2 text-sm'
  const activeCls = 'bg-(--nav-bg-active) text-(--nav-text-active) font-medium'
  const idleCls = 'text-(--nav-text) hover:bg-(--nav-bg-hover) hover:text-(--nav-text-active)'
  const leafStyle = ({ isActive }: { isActive: boolean }) => `${base} ${isActive ? activeCls : idleCls}`

  // Breadcrumb (Konzept-Kopfzeile): Wurzel = Bereich/Gruppe, Blatt = aktuelle Seite.
  // Direkt aus NAV abgeleitet (robust auch auf Detailseiten via startsWith). Die Wurzel
  // führt in den Bereich zurück; das Blatt ist reine Textangabe.
  let crumbRoot = 'Übersicht'
  let crumbLeaf: string | undefined
  let crumbTo = '/'
  for (const e of NAV) {
    if (isGroup(e)) {
      const child = e.children.find((c) => pathname === c.to || pathname.startsWith(c.to + '/'))
      if (child) { crumbRoot = e.label; crumbLeaf = child.label; crumbTo = child.to; break }
    } else if (pathname === e.to || (e.to !== '/' && pathname.startsWith(e.to + '/'))) {
      crumbRoot = e.label; crumbLeaf = undefined; crumbTo = e.to; break
    }
  }
  // Rollenlabel für den Nutzerblock am Schienenfuß (Anzeige; die echte Rechteprüfung
  // bleibt serverseitig). „Büro" deckt admin/office ab, bis die 6 Rollen kommen.
  const roleLabel = ROLE_LABEL[me?.role ?? 'office'] ?? 'Büro'
  const userName = me?.displayName || me?.email || 'Angemeldet'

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
    <div className="min-h-dvh md:grid md:grid-cols-[var(--sidebar-w)_minmax(0,1fr)]">
      {/* Skip-Link (A11y): erste Tab-Station, springt an den Hauptinhalt. */}
      <a href="#hauptinhalt" className="skip-link">Zum Inhalt springen</a>
      {/* Navigationsschiene (Desktop) — immer dunkel (nav-rail), pinnt auf Viewport-Höhe,
          Nutzerblock/Steuerung sinken per mt-auto an den Fuß. */}
      <aside className="nav-rail shell-sidebar hidden bg-(--nav-bg) p-3 text-(--nav-text) md:flex md:flex-col md:sticky md:top-0 md:h-dvh md:overflow-y-auto">
        <div className="mb-6 flex min-w-0 items-center gap-2 px-1">
          <span className="plakette shrink-0 text-(--nav-brand)" aria-hidden="true">WM</span>
          <span className="min-w-0 truncate text-sm font-semibold text-(--nav-brand)">Wartungsmanager</span>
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

        {/* Fuß der Schiene: Nutzerblock (Anzeige) + Design-Umschalter + Abmelden. */}
        <div className="mt-auto pt-6">
          <div className="mb-3 border-t border-(--nav-line) pt-3">
            <div className="truncate px-1 text-sm font-medium text-(--nav-text-active)">{userName}</div>
            <div className="px-1 text-2xs text-(--nav-text)">{roleLabel} · {me?.orgName}</div>
          </div>
          <button
            onClick={() => setDark(!dark)}
            aria-pressed={dark}
            className="flex w-full items-center gap-2 rounded-(--radius-md) px-3 py-2 text-sm text-(--nav-text) hover:bg-(--nav-bg-hover) hover:text-(--nav-text-active)"
          >
            {dark ? <Sun size={16} aria-hidden="true" /> : <Moon size={16} aria-hidden="true" />}
            {dark ? 'Helles Design' : 'Dunkles Design'}
          </button>
          <button
            onClick={() => void logout()}
            className="mt-1 flex w-full items-center gap-2 rounded-(--radius-md) px-3 py-2 text-sm text-(--nav-text) hover:bg-(--nav-bg-hover) hover:text-(--nav-text-active)"
          >
            <LogOut size={16} aria-hidden="true" />
            Abmelden
          </button>
        </div>
      </aside>

      {/* Inhaltsspalte: Kopfzeile (Breadcrumb + Suche) über dem Hauptinhalt. min-w-0,
          damit breite Tabellen in ihrem Container scrollen statt die Seite zu sprengen. */}
      <div className="flex min-w-0 flex-col">
      {/* Kopfzeile (Desktop): Breadcrumb links, Command-Palette-Auslöser rechts (Konzept). */}
      <header className="sticky top-0 z-(--z-sticky) hidden h-(--topbar-h) items-center gap-4 border-b border-(--color-line) bg-(--color-surface-raised) px-6 md:flex">
        <nav aria-label="Brotkrumen" className="flex min-w-0 items-center gap-2 text-sm">
          <NavLink to={crumbTo} className="truncate text-(--color-ink-muted) hover:text-(--color-ink)">{crumbRoot}</NavLink>
          {crumbLeaf && (<>
            <span aria-hidden="true" className="text-(--color-ink-muted) opacity-60">/</span>
            <span aria-current="page" className="truncate font-semibold text-(--color-ink)">{crumbLeaf}</span>
          </>)}
        </nav>
        <div className="flex-1" />
        {/* Command Palette öffnen (⌘K/„/"). Sucht & springt; rollengefiltert. */}
        <button
          type="button"
          onClick={() => setPaletteOpen(true)}
          data-testid="shell-command-open"
          className="flex h-8 w-72 max-w-[40vw] items-center gap-2 rounded-(--radius-md) border border-(--color-line) bg-(--color-surface) px-3 text-left text-sm text-(--color-ink-muted) hover:border-(--border-strong)"
        >
          <Search size={15} aria-hidden="true" />
          <span className="flex-1 truncate">Kunde, Anlage, Auftrag …</span>
          <kbd className="rounded border border-(--color-line) px-1.5 py-0.5 font-mono text-2xs">⌘K</kbd>
        </button>
      </header>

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
          <Route path="angebote" element={<NurAbrechnung><Angebote /></NurAbrechnung>} />
          <Route path="angebote/:id" element={<NurAbrechnung><AngebotDetail /></NurAbrechnung>} />
          <Route path="rechnungen" element={<NurAbrechnung><Rechnungen /></NurAbrechnung>} />
          <Route path="rechnungen/:id" element={<NurAbrechnung><RechnungDetail /></NurAbrechnung>} />
          <Route path="offene-posten" element={<NurAbrechnung><OffenePosten /></NurAbrechnung>} />
          <Route path="vertraege" element={<NurAbrechnung><Vertraege /></NurAbrechnung>} />
          <Route path="vertraege/:id" element={<NurAbrechnung><VertragDetail /></NurAbrechnung>} />
          <Route path="auswertungen" element={<NurBuero><Auswertungen /></NurBuero>} />
          <Route path="lager" element={<NurBuero><Lager /></NurBuero>} />
          <Route path="lager/:id" element={<NurBuero><LagerDetail /></NurBuero>} />
          <Route path="nachrichten" element={<Nachrichten />} />
          <Route path="heute" element={<Heute />} />
          <Route path="protokoll/:protocolId" element={<Protokoll />} />
          <Route path="chancen" element={<Verkaufschancen />} />
          <Route path="einstellungen" element={<Einstellungen />} />
          {/* Design-Phase 0: interne Primitive-Vorschau (nicht in der Navigation). */}
          <Route path="ui-preview" element={<UiPreview />} />
          {/* Prüfbefund: Es gab KEINE Catch-all-Route — ein Tippfehler in der URL
              rendert sonst eine leere Shell ohne jede Rückmeldung. */}
          <Route path="*" element={<SeiteNichtGefunden />} />
        </Routes>
      </main>
      </div>

      {/* Bottom-Tabs (Mobil) — Bereiche wie in der Sidebar; Unterseiten über die Tab-Leiste oben. */}
      <nav aria-label="Hauptnavigation (mobil)"
        className="shell-tabs fixed inset-x-0 bottom-0 flex border-t border-(--color-line) bg-(--color-surface-raised) md:hidden">
        {entries.map((e) => {
          // min-w-0: Tabs dürfen unter ihre Wortbreite schrumpfen (Text bricht um),
          // sonst überliefe die Leiste bei vielen Einträgen horizontal (ADR-0051).
          // Zweitprüfung Etappe 2 (Z-19): Die Tabs waren gemessen 56×40 px — unter den 44 px, die
          // Apple HIG und Android (48 dp) als Mindestgröße für Touch-Ziele nennen. Das ist die
          // Leiste, die der Monteur mit dem Daumen bedient, oft im Handschuh und auf der Leiter.
          // min-h-11 = 44 px, flex/items-center hält den umbrechenden Text dabei mittig.
          const cls = (active: boolean) =>
            `flex min-h-11 min-w-0 flex-1 items-center justify-center px-0.5 py-2 text-center text-xs ${
              active ? 'font-semibold text-(--color-accent)' : 'text-(--color-ink-muted)'}`
          return isGroup(e) ? (
            <NavLink key={e.label} to={e.children[0].to} className={cls(activeGroup === e)}>
              {e.label}
            </NavLink>
          ) : (
            <NavLink key={e.to} to={e.to} end className={({ isActive }) => cls(isActive)}>
              {e.label}
            </NavLink>
          )
        })}
      </nav>

      <CommandPalette
        open={paletteOpen}
        onClose={() => setPaletteOpen(false)}
        commands={paletteCommands}
        placeholder="Kunde, Anlage, Auftrag, Seriennummer …"
      />
    </div>
  )
}
