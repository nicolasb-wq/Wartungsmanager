// Offene Posten (Büro-only) — alle gestellten, noch nicht bezahlten Rechnungen auf einen Blick,
// überfällige zuerst. Zeigt Fälligkeit, Tage überfällig, Mahnstufe und den offenen Betrag
// (Rechnung + Mahngebühr) und verlinkt ins Detail, wo gemahnt/als bezahlt markiert wird.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { invoicesApi } from '../api'
import { ApiError } from '../api/http/client'
import { formatCents } from '../lib/money'
import { dunningStageLabel } from '../lib/dunning'
import StatusBadge from '../components/StatusBadge'
import { EmptyState, ListSkeleton, LoadError } from '../components/ListStates'
import { localDay } from '../lib/plan'

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('de-DE') : '—'
}

// Ganze Tage zwischen Fälligkeit und heute (positiv = überfällig). Datum ohne Uhrzeit.
function daysOverdue(dueOn: string | null, heute: string): number | null {
  if (!dueOn) return null
  const ms = new Date(heute).getTime() - new Date(dueOn).getTime()
  return Math.round(ms / 86_400_000)
}

export default function OffenePosten() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['invoices', 'open'], queryFn: () => invoicesApi.openItems() })
  const heute = localDay(new Date())   // FE-2: lokaler Tag, nicht UTC (Überfällig/Tage-überfällig)

  // Sammel-Mahnung (ADR-0075): alle überfälligen auf einmal mahnen.
  const mahnlauf = useMutation({
    mutationFn: () => invoicesApi.runReminders(),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['invoices'] })
      qc.invalidateQueries({ queryKey: ['report'] })
    },
  })
  const overdueCount = q.data?.overdueCount ?? 0

  return (
    <section className="mx-auto max-w-4xl">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-xl font-semibold">Offene Posten</h1>
        {overdueCount > 0 && (
          <button
            data-testid="sammel-mahnung"
            disabled={mahnlauf.isPending}
            onClick={() => {
              if (window.confirm(`${overdueCount} überfällige Rechnung(en) jetzt mahnen? Jede rückt eine Mahnstufe weiter.`))
                mahnlauf.mutate()
            }}
            className="rounded border border-(--color-overdue) px-3 py-2 text-sm font-medium text-(--color-overdue) disabled:opacity-40">
            {mahnlauf.isPending ? 'Mahnt …' : `Überfällige mahnen (${overdueCount})`}
          </button>
        )}
      </div>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Gestellte, noch nicht bezahlte Rechnungen — die mit der frühesten Fälligkeit oben. Zum
        Mahnen oder „Als bezahlt markieren" die Rechnung öffnen.
      </p>

      {/* Z-03: `failed` MUSS sichtbar sein. Seit der Sammellauf serverseitig pro Rechnung abfängt,
          endet ein Totalausfall (PDF-Erzeugung oder SMTP weg) nicht mehr in einem Fehler, sondern in
          einem 200 mit sent: 0, failed: 12. Ohne diese Anzeige stand da ein grüner Kasten
          „0 von 12 verschickt" — der Betrieb hätte geglaubt, gemahnt zu haben. Ging KEINE Mahnung
          raus, obwohl Fehler auftraten, ist das kein Erfolg, sondern eine Warnung (role="alert"). */}
      {mahnlauf.isSuccess && (() => {
        const d = mahnlauf.data
        const raus = d.sent + d.redirectedTestMode
        const totalAusfall = raus === 0 && d.failed > 0
        return (
          <p role={totalAusfall ? 'alert' : 'status'} data-testid="sammel-mahnung-ergebnis"
            className={`mt-3 rounded-lg border bg-(--color-surface-raised) px-3 py-2 text-sm ${
              totalAusfall
                ? 'border-(--color-overdue) text-(--color-overdue)'
                : d.failed > 0
                  ? 'border-(--color-warn) text-(--color-warn)'
                  : 'border-(--color-ok) text-(--color-ok)'}`}>
            Sammel-Mahnung: {raus} von {d.total} verschickt
            {d.redirectedTestMode > 0 && ' (Testmodus → Betriebsadresse)'}
            {d.noRecipient > 0 && ` · ${d.noRecipient} ohne E-Mail übersprungen`}
            {d.failed > 0 && ` · ${d.failed} fehlgeschlagen — bitte erneut versuchen`}.
          </p>
        )
      })()}
      {mahnlauf.isError && (
        <p role="alert" className="mt-3 text-sm text-(--color-overdue)">
          {mahnlauf.error instanceof ApiError ? mahnlauf.error.message : 'Sammel-Mahnung fehlgeschlagen.'}
        </p>
      )}

      {q.isPending && <ListSkeleton rows={5} label="Offene Posten werden geladen …" />}
      {q.isError && (
        <LoadError message="Offene Posten konnten nicht geladen werden." onRetry={() => void q.refetch()} />
      )}
      {q.data && q.data.count === 0 && (
        <EmptyState
          title="Keine offenen Posten."
          hint="Alle gestellten Rechnungen sind bezahlt — nichts zu tun."
          action={{ label: 'Zu den Rechnungen', to: '/rechnungen' }} />
      )}

      {q.data && q.data.count > 0 && (
        <>
          {/* Kennzahlen */}
          <div className="mt-4 grid grid-cols-2 gap-3 sm:grid-cols-3">
            <Kennzahl label="Offen gesamt" value={formatCents(q.data.openTotalCents)}
              sub={`${q.data.count} Rechnung${q.data.count === 1 ? '' : 'en'}`} />
            <Kennzahl label="Davon überfällig" value={formatCents(q.data.overdueOpenCents)}
              sub={`${q.data.overdueCount} überfällig`} tone={q.data.overdueCount > 0 ? 'over' : undefined} />
          </div>

          <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line) bg-(--color-surface-raised)">
            <table className="w-full text-sm">
              <thead>
                <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
                  <th className="p-2 font-medium">Nr.</th>
                  <th className="p-2 font-medium">Kunde</th>
                  <th className="p-2 font-medium">Fällig</th>
                  <th className="p-2 font-medium">Status</th>
                  <th className="p-2 text-right font-medium">Offen</th>
                </tr>
              </thead>
              <tbody>
                {q.data.items.map((r) => {
                  const tage = daysOverdue(r.dueOn, heute)
                  const ueberfaellig = tage !== null && tage > 0
                  return (
                    <tr key={r.id} className="border-b border-(--color-line) last:border-0 align-top">
                      <td className="p-2 font-mono">
                        <Link to={`/rechnungen/${r.id}`} className="text-(--color-accent) hover:underline">
                          {r.number === null ? '(Entwurf)' : `#${r.number}`}
                        </Link>
                      </td>
                      <td className="p-2">{r.customerName}</td>
                      <td className="p-2 whitespace-nowrap">
                        <span className={ueberfaellig ? 'text-(--color-overdue)' : ''}>{formatDate(r.dueOn)}</span>
                        {ueberfaellig && (
                          <span className="ml-1 text-xs text-(--color-overdue)">({tage} T. überfällig)</span>
                        )}
                      </td>
                      <td className="p-2">
                        {r.reminderLevel > 0
                          ? <StatusBadge tone="over" label={dunningStageLabel(r.reminderLevel)} />
                          : ueberfaellig
                            ? <StatusBadge tone="due" label="Überfällig" />
                            : <StatusBadge tone="info" label="Offen" />}
                      </td>
                      <td className="p-2 text-right tabular-nums whitespace-nowrap">
                        {formatCents(r.openCents)}
                        {r.reminderFeeCents > 0 && (
                          <span className="block text-xs text-(--color-ink-muted)">
                            inkl. {formatCents(r.reminderFeeCents)} Mahngebühr
                          </span>
                        )}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        </>
      )}
    </section>
  )
}

function Kennzahl({ label, value, sub, tone }: {
  label: string; value: string; sub: string; tone?: 'over'
}) {
  return (
    <div className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3">
      <span className="block text-xs text-(--color-ink-muted)">{label}</span>
      <span className={`block text-lg font-semibold tabular-nums ${tone === 'over' ? 'text-(--color-overdue)' : ''}`}>
        {value}
      </span>
      <span className="block text-xs text-(--color-ink-muted)">{sub}</span>
    </div>
  )
}
