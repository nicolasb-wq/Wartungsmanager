// Übersicht (AP 4.4): Kacheln „Fällig diesen Monat" / „Überfällig" aus den
// Aufgaben plus eine schlichte /health-Statusanzeige der API.
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { customersApi, tasksApi } from '../api'
import { useAuth } from '../auth/AuthContext'
import { RetentionNotice } from '../components/RetentionNotice'
import { ampelFor } from '../lib/ampel'
import { localDay } from '../lib/plan'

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

  const { data: tasks } = useQuery({ queryKey: ['tasks'], queryFn: tasksApi.list })
  // Datenaufbewahrung (ADR-0038): fällige Kandidaten dem Admin auf der Landeseite
  // zeigen. Nur für Admins abfragen (der Endpoint ist admin-gated).
  const { isAdmin } = useAuth()
  const { data: retention } = useQuery({
    queryKey: ['retention'], queryFn: customersApi.retentionCandidates, enabled: isAdmin,
  })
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

      <div className="mt-4 grid gap-3 sm:grid-cols-2">
        <Link to="/aufgaben"
          className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4 hover:border-(--color-accent)">
          <p className="text-sm text-(--color-ink-muted)">Fällig diesen Monat</p>
          <p className="mt-1 text-2xl font-semibold text-(--color-warn)">{faellig}</p>
        </Link>
        <Link to="/aufgaben"
          className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4 hover:border-(--color-accent)">
          <p className="text-sm text-(--color-ink-muted)">Überfällig</p>
          <p className="mt-1 text-2xl font-semibold text-(--color-overdue)">{ueberfaellig}</p>
        </Link>
      </div>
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
