// Übersicht (Design-Phase: Dashboard) — rollenbasierte Kennzahlen als KPI-Kacheln plus
// die „Braucht deine Entscheidung"-Warteschlange (Konzept): die dringlichsten Posten aus
// Aufgaben, Rechnungen und Verträgen an einer Stelle, jeder mit direktem Weg zur Handlung.
// Rein additiv: dieselben Datenquellen wie zuvor, keine neuen Endpunkte. Die Rollen-Gates
// (isOffice/isAdmin) sind nur Anzeige — die echte Rechteprüfung bleibt serverseitig.
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { ChevronRight } from 'lucide-react'
import { contractsApi, customersApi, invoicesApi } from '../api'
import { cachedTaskList } from '../api/offlineReads'
import { useAuth } from '../auth/AuthContext'
import { RetentionNotice } from '../components/RetentionNotice'
import StatusBadge, { type StatusTone } from '../components/StatusBadge'
import { LoadError } from '../components/ListStates'
import { Card, Metric } from '../ui'
import { ampelFor } from '../lib/ampel'
import { localDay } from '../lib/plan'
import { formatCents } from '../lib/money'

async function fetchHealth(): Promise<{ status: string }> {
  // Absichtlich same-origin /health (kein VITE_API_BASE): hinter Caddy proxyt
  // dieser Pfad auf die API; im Vite-Dev-Proxy ebenso. Reine Statusanzeige.
  const res = await fetch('/health')
  if (!res.ok) throw new Error(`API antwortet mit ${res.status}`)
  return res.json()
}

// Tagesdatum als Kicker („Dienstag, 28. Juli") — Europe/Berlin, deutsche Schreibweise.
function heuteLabel(): string {
  return new Intl.DateTimeFormat('de-DE', {
    weekday: 'long', day: 'numeric', month: 'long', timeZone: 'Europe/Berlin',
  }).format(new Date())
}

interface Decision {
  id: string
  to: string
  title: string
  meta: string
  tone: StatusTone
  tag: string
}

export default function Dashboard() {
  const { data, error, isPending } = useQuery({
    queryKey: ['health'],
    queryFn: fetchHealth,
    retry: 1,
  })

  const zustand = isPending
    ? { farbe: 'text-(--color-warn)', text: 'prüft …' }
    : error
      ? { farbe: 'text-(--color-overdue)', text: 'nicht erreichbar' }
      : { farbe: 'text-(--color-ok)', text: data!.status }

  // Zweitprüfung Etappe 6 (Z-34): MUSS `cachedTaskList` sein, nicht `tasksApi.list`.
  // React Query schlüsselt seinen Cache allein über den queryKey. Fünf Seiten teilen sich
  // ['tasks']; wer den Abruf ZUERST auslöst, bestimmt die Abruffunktion, alle anderen
  // bekommen die Daten, ohne ihre eigene je auszuführen. Mit der ungecachten Variante hier
  // hiess das: wer über die Übersicht einsteigt (die Startseite!) und dann auf „Heute" geht,
  // bekommt die Aufgabenliste NIE in den Offline-Speicher gespiegelt — der Monteur fährt
  // ohne Daten los, ohne dass irgendetwas darauf hinweist.
  const tasksQ = useQuery({
    queryKey: ['tasks'], queryFn: cachedTaskList, networkMode: 'always',
  })
  const tasks = tasksQ.data
  // Datenaufbewahrung (ADR-0038): fällige Kandidaten dem Admin auf der Landeseite
  // zeigen. Nur für Admins abfragen (der Endpoint ist admin-gated).
  const { isAdmin, isOffice } = useAuth()
  // Finanzüberblick (Offene Posten) — nur fürs Büro (der Endpoint ist office-gated).
  const openQ = useQuery({
    queryKey: ['invoices', 'open'], queryFn: () => invoicesApi.openItems(), enabled: isOffice,
  })
  const open = openQ.data
  const { data: retention } = useQuery({
    queryKey: ['retention'], queryFn: customersApi.retentionCandidates, enabled: isAdmin,
  })
  // Wiederkehrender Umsatz (P6) — nur fürs Büro.
  const revQ = useQuery({
    queryKey: ['contract-summary'], queryFn: () => contractsApi.summary(), enabled: isOffice,
  })
  const rev = revQ.data
  // v2-Design-Fund B7: Beim Laden/Fehler zeigten die Kacheln stilles „0 überfällig"/„€0,00" —
  // ein Fehler las sich als Entwarnung (genau der Fehler, der auf Aufgaben/Heute/Plan schon
  // behoben ist). Deshalb: Zahlen erst bei geladenen Daten; sonst „…"/„—" und ein Retry-Banner.
  const kachel = (q: { isPending: boolean; isError: boolean }, wert: string) =>
    q.isPending ? '…' : q.isError ? '—' : wert
  const kachelnFehler = tasksQ.isError || (isOffice && (openQ.isError || revQ.isError))
  const kachelnNeu = () => {
    void tasksQ.refetch()
    if (isOffice) { void openQ.refetch(); void revQ.refetch() }
  }
  const today = localDay(new Date())   // lokaler Tag (nicht UTC) — konsistent zu Plan/Aufgaben
  const ueberfaellig = (tasks ?? []).filter(
    (t) => ampelFor(t.status, t.dueUntil, t.dueFrom, today) === 'overdue').length
  // „Fällig diesen Monat" OHNE die bereits Überfälligen (sonst doppelt gezählt).
  const faellig = (tasks ?? []).filter(
    (t) => t.status === 'due' && t.dueFrom.slice(0, 7) === today.slice(0, 7)
      && ampelFor(t.status, t.dueUntil, t.dueFrom, today) !== 'overdue').length

  // Entscheidungs-Warteschlange: dringlichste zuerst (überfällig → fällig → Hinweis). Nur
  // Posten, die es wirklich gibt; jede Rolle sieht nur ihre. Leer ⇒ Ruhe-Zustand unten.
  const decisions: Decision[] = []
  if (ueberfaellig > 0)
    decisions.push({ id: 'tasks-over', to: '/aufgaben', tone: 'over', tag: 'Überfällig',
      title: `${ueberfaellig} überfällige ${ueberfaellig === 1 ? 'Wartung' : 'Wartungen'}`,
      meta: 'Frist überschritten — bitte terminieren' })
  if (isOffice && (open?.overdueCount ?? 0) > 0)
    decisions.push({ id: 'inv-over', to: '/offene-posten', tone: 'over', tag: 'Zahlung',
      title: `${open!.overdueCount} überfällige ${open!.overdueCount === 1 ? 'Rechnung' : 'Rechnungen'}`,
      meta: `${formatCents(open!.overdueOpenCents)} offen` })
  if (faellig > 0)
    decisions.push({ id: 'tasks-due', to: '/aufgaben', tone: 'due', tag: 'Fällig',
      title: `${faellig} ${faellig === 1 ? 'Wartung' : 'Wartungen'} fällig diesen Monat`,
      meta: 'Noch nicht terminiert' })
  if (isOffice && (rev?.expiring.length ?? 0) > 0)
    decisions.push({ id: 'contracts', to: '/vertraege', tone: 'due', tag: 'Vertrag',
      title: `${rev!.expiring.length} ${rev!.expiring.length === 1 ? 'Vertrag läuft' : 'Verträge laufen'} bald aus`,
      meta: 'In den nächsten 90 Tagen' })

  return (
    <section className="space-y-6">
      <header>
        <p className="text-2xs font-semibold uppercase tracking-wider text-(--color-ink-muted)">{heuteLabel()}</p>
        <h1 className="text-xl font-semibold">Übersicht</h1>
      </header>

      {isAdmin && <RetentionNotice count={retention?.customers.length ?? 0} />}

      {kachelnFehler && (
        <LoadError message="Einige Kennzahlen konnten nicht geladen werden." onRetry={kachelnNeu} />
      )}

      {/* KPI-Kacheln (rollenabhängig). Metric trägt Ton als Farbe UND Text (Design-Regel 2). */}
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Link to="/aufgaben" className="rounded-(--radius-lg) transition-colors hover:opacity-90">
          <Card elevation="sm" className="h-full">
            <Metric tone="warn" value={kachel(tasksQ, String(faellig))} label="Fällig diesen Monat"
              sub="Wartungen mit Frist im laufenden Monat" />
          </Card>
        </Link>
        <Link to="/aufgaben" className="rounded-(--radius-lg) transition-colors hover:opacity-90">
          <Card elevation="sm" className="h-full">
            <Metric tone={ueberfaellig > 0 ? 'over' : 'neutral'} value={kachel(tasksQ, String(ueberfaellig))}
              label="Überfällig" sub="Frist bereits überschritten" />
          </Card>
        </Link>
        {isOffice && (<>
          <Link to="/offene-posten" className="rounded-(--radius-lg) transition-colors hover:opacity-90" data-testid="dashboard-finanzen">
            <Card elevation="sm" className="h-full">
              <Metric tone={(open?.overdueCount ?? 0) > 0 ? 'over' : 'neutral'}
                value={kachel(openQ, formatCents(open?.openTotalCents ?? 0))}
                label="Offene Rechnungen"
                sub={`${open?.count ?? 0} offen · ${open?.overdueCount ?? 0} überfällig`} />
            </Card>
          </Link>
          {(rev?.activeCount ?? 0) > 0 ? (
            <Link to="/vertraege" className="rounded-(--radius-lg) transition-colors hover:opacity-90" data-testid="dashboard-vertragsumsatz">
              <Card elevation="sm" className="h-full">
                <Metric tone="ok" value={formatCents(rev!.mrrCents)} label="Wiederkehrender Umsatz"
                  sub={`MRR · ${formatCents(rev!.arrCents)} ARR · ${rev!.activeCount} aktiv`} />
              </Card>
            </Link>
          ) : (
            <Card elevation="sm" className="h-full">
              <Metric value={kachel(revQ, String(rev?.activeCount ?? 0))} label="Aktive Verträge"
                sub="Noch keine laufenden Wartungsverträge" />
            </Card>
          )}
        </>)}
      </div>

      {/* „Braucht deine Entscheidung" — die dringlichsten Posten mit direktem Weg zur Handlung.
          Bewusst KEIN Card-Primitive: Kopf und Zeilen sollen randlos bis zur Kante laufen. */}
      <div className="overflow-hidden rounded-(--radius-lg) border border-(--color-line) bg-(--color-surface-raised) shadow-(--shadow-sm)">
        <div className="flex items-center justify-between border-b border-(--color-line) px-4 py-3">
          <h2 className="text-2xs font-semibold uppercase tracking-wider text-(--color-ink-muted)">Braucht deine Entscheidung</h2>
          <span className="text-xs text-(--color-ink-muted)">{decisions.length === 0 ? 'nichts offen' : `${decisions.length} offen`}</span>
        </div>
        {decisions.length === 0 ? (
          <p className="px-4 py-8 text-center text-sm text-(--color-ink-muted)">
            Nichts Dringendes. Für heute liegt nichts in der Warteschlange.
          </p>
        ) : (
          <ul>
            {decisions.map((d) => (
              <li key={d.id}>
                <Link to={d.to}
                  className="flex items-center gap-3 border-b border-(--color-line) px-4 py-3 last:border-b-0 hover:bg-(--color-surface)">
                  <div className="min-w-0 flex-1">
                    <p className="truncate text-sm font-semibold text-(--color-ink)">{d.title}</p>
                    <p className="truncate text-xs text-(--color-ink-muted)">{d.meta}</p>
                  </div>
                  <StatusBadge tone={d.tone} label={d.tag} />
                  <ChevronRight size={16} aria-hidden="true" className="text-(--color-ink-muted)" />
                </Link>
              </li>
            ))}
          </ul>
        )}
      </div>

      <div className="flex items-center gap-3 rounded-(--radius-lg) border border-(--color-line) bg-(--color-surface-raised) p-4">
        <span className={`plakette ${zustand.farbe}`}>API</span>
        <div>
          <p className="text-sm text-(--color-ink-muted)">Backend-Verbindung</p>
          <p className="font-medium">{zustand.text}</p>
        </div>
      </div>
    </section>
  )
}
