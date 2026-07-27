// Übersicht (AP 4.4): Kacheln „Fällig diesen Monat" / „Überfällig" aus den
// Aufgaben plus eine schlichte /health-Statusanzeige der API.
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { contractsApi, customersApi, invoicesApi } from '../api'
import { cachedTaskList } from '../api/offlineReads'
import { useAuth } from '../auth/AuthContext'
import { RetentionNotice } from '../components/RetentionNotice'
import { LoadError } from '../components/ListStates'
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

  return (
    <section>
      <h1 className="text-xl font-semibold">Übersicht</h1>

      {isAdmin && <RetentionNotice count={retention?.customers.length ?? 0} />}

      {kachelnFehler && (
        <LoadError message="Einige Kennzahlen konnten nicht geladen werden." onRetry={kachelnNeu} />
      )}

      <div className="mt-4 grid gap-3 sm:grid-cols-2">
        <Link to="/aufgaben"
          className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4 hover:border-(--color-accent)">
          <p className="text-sm text-(--color-ink-muted)">Fällig diesen Monat</p>
          <p className="mt-1 text-2xl font-semibold text-(--color-warn)">{kachel(tasksQ, String(faellig))}</p>
        </Link>
        <Link to="/aufgaben"
          className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4 hover:border-(--color-accent)">
          <p className="text-sm text-(--color-ink-muted)">Überfällig</p>
          <p className="mt-1 text-2xl font-semibold text-(--color-overdue)">{kachel(tasksQ, String(ueberfaellig))}</p>
        </Link>
      </div>
      {/* Finanzüberblick — nur Büro. Offene Posten + davon überfällig, verlinkt in die Liste. */}
      {isOffice && (
        <div className="mt-4 grid gap-3 sm:grid-cols-2" data-testid="dashboard-finanzen">
          <Link to="/offene-posten"
            className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4 hover:border-(--color-accent)">
            <p className="text-sm text-(--color-ink-muted)">Offene Rechnungen</p>
            <p className="mt-1 text-2xl font-semibold tabular-nums">
              {kachel(openQ, formatCents(open?.openTotalCents ?? 0))}</p>
            <p className="text-xs text-(--color-ink-muted)">{open?.count ?? 0} offen</p>
          </Link>
          <Link to="/offene-posten"
            className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4 hover:border-(--color-accent)">
            <p className="text-sm text-(--color-ink-muted)">Davon überfällig</p>
            <p className={`mt-1 text-2xl font-semibold tabular-nums ${
              (open?.overdueCount ?? 0) > 0 ? 'text-(--color-overdue)' : ''}`}>
              {kachel(openQ, formatCents(open?.overdueOpenCents ?? 0))}
            </p>
            <p className="text-xs text-(--color-ink-muted)">{open?.overdueCount ?? 0} überfällig</p>
          </Link>
        </div>
      )}

      {/* Wiederkehrender Umsatz aus Wartungsverträgen — nur Büro. */}
      {isOffice && (rev?.activeCount ?? 0) > 0 && (
        <div className="mt-4 grid gap-3 sm:grid-cols-2" data-testid="dashboard-vertragsumsatz">
          <Link to="/vertraege"
            className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4 hover:border-(--color-accent)">
            <p className="text-sm text-(--color-ink-muted)">Wiederkehrender Umsatz</p>
            <p className="mt-1 text-2xl font-semibold tabular-nums text-(--color-ok)">{formatCents(rev!.mrrCents)}</p>
            <p className="text-xs text-(--color-ink-muted)">MRR · {formatCents(rev!.arrCents)} ARR · {rev!.activeCount} aktiv</p>
          </Link>
          <Link to="/auswertungen"
            className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4 hover:border-(--color-accent)">
            <p className="text-sm text-(--color-ink-muted)">Verträge laufen bald aus</p>
            <p className={`mt-1 text-2xl font-semibold tabular-nums ${
              rev!.expiring.length > 0 ? 'text-(--color-warn)' : ''}`}>{rev!.expiring.length}</p>
            <p className="text-xs text-(--color-ink-muted)">in den nächsten 90 Tagen</p>
          </Link>
        </div>
      )}

      <div className="mt-4 flex items-center gap-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
        <span className={`plakette ${zustand.farbe}`}>API</span>
        <div>
          <p className="text-sm text-(--color-ink-muted)">Backend-Verbindung</p>
          <p className="font-medium">{zustand.text}</p>
        </div>
      </div>

    </section>
  )
}
