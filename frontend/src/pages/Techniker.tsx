// ADR-0051 (④a) — Büro-Seite „Techniker": je aktivem Techniker Auslastung (relativ zum
// meistausgelasteten), zugeordnete Kunden und vergangene/kommende Termine. Reine Lese-
// Ansicht; die Zählregeln + der Org-Scope liegen im Backend (office-only Endpoint).
import { useQuery } from '@tanstack/react-query'
import { techniciansApi } from '../api'
import { statusLabel, type TaskStatus } from '../lib/ampel'
import type { TechnicianAppointment, TechnicianOverview } from '../api/types'

const fmtTermin = (iso: string) =>
  new Date(iso).toLocaleDateString('de-DE', {
    weekday: 'short', day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit',
  })

export default function Techniker() {
  const q = useQuery({ queryKey: ['technicians', 'overview'], queryFn: () => techniciansApi.overview() })

  return (
    <section className="mx-auto max-w-3xl">
      <h1 className="text-xl font-semibold">Techniker</h1>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Auslastung, zugeordnete Kunden und Termine je Techniker.
      </p>

      {q.isPending && <p role="status" className="mt-4 text-(--color-ink-muted)">Lädt …</p>}
      {q.isError && (
        <p role="alert" className="mt-4 text-sm text-(--color-warn)">
          Übersicht konnte nicht geladen werden.
        </p>
      )}
      {q.isSuccess && q.data.length === 0 && (
        <p className="mt-4 text-sm text-(--color-ink-muted)">
          Noch keine aktiven Techniker angelegt (unter „Einstellungen → Benutzer").
        </p>
      )}
      {q.isSuccess && q.data.length > 0 && (
        <div className="mt-4 space-y-4">
          {(() => {
            const maxUpcoming = Math.max(1, ...q.data.map((t) => t.upcomingCount))
            return q.data.map((t) => <TechCard key={t.id} t={t} maxUpcoming={maxUpcoming} />)
          })()}
        </div>
      )}
    </section>
  )
}

function TechCard({ t, maxUpcoming }: { t: TechnicianOverview; maxUpcoming: number }) {
  const pct = Math.round((t.upcomingCount / maxUpcoming) * 100)
  return (
    <article className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <header className="flex items-baseline justify-between gap-3">
        <h2 className="font-semibold">{t.name}</h2>
        <span className="text-xs text-(--color-ink-muted)">
          {t.upcomingCount} kommend · {t.next7Count} diese Woche · {t.openCount} offen
        </span>
      </header>

      {/* Auslastungsanzeige — RELATIV zum meistausgelasteten Techniker (ehrlich, ohne
          erfundene Kapazitätszahl). */}
      <div className="mt-2" aria-label={`Auslastung ${pct}% (relativ)`}>
        <div className="h-2 w-full overflow-hidden rounded-full bg-(--color-surface)">
          <div className="h-full rounded-full bg-(--color-accent)" style={{ width: `${pct}%` }} />
        </div>
      </div>

      {t.customers.length > 0 && (
        <div className="mt-3 flex flex-wrap gap-1.5">
          {t.customers.map((c) => (
            <span key={c} className="rounded-full border border-(--color-line) px-2 py-0.5 text-xs text-(--color-ink-muted)">
              {c}
            </span>
          ))}
        </div>
      )}

      <div className="mt-3 grid gap-4 sm:grid-cols-2">
        <ApptList title="Kommende Termine" items={t.upcoming} empty="Keine kommenden Termine." />
        <ApptList title="Zuletzt erledigt" items={t.recentPast} empty="Noch keine Termine." />
      </div>
    </article>
  )
}

function ApptList({ title, items, empty }: { title: string; items: TechnicianAppointment[]; empty: string }) {
  return (
    <div>
      <h3 className="mb-1 text-xs font-medium tracking-wide text-(--color-ink-muted) uppercase">{title}</h3>
      {items.length === 0 ? (
        <p className="text-sm text-(--color-ink-muted)">{empty}</p>
      ) : (
        <ul className="space-y-1">
          {items.map((a) => (
            <li key={a.taskId} className="text-sm">
              <span className="font-medium">{a.customerName}</span>
              <span className="text-(--color-ink-muted)"> — {a.assetLabel}</span>
              <span className="block text-xs text-(--color-ink-muted)">
                {fmtTermin(a.start)} Uhr · {a.city} · {statusLabel[a.status as TaskStatus] ?? a.status}
              </span>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
