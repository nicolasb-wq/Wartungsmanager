// D4 (ADR-0065) — Auswertungen (Büro-only): Jahres-Kennzahlen über Rechnungen, Angebote,
// Wartungen und Mängel. Jahr umschaltbar. „Aktuell"-Kacheln sind Momentanwerte
// (jahresunabhängig), die Jahres-Kacheln beziehen sich auf das gewählte Jahr.
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { contractsApi, invoicesApi, reportsApi } from '../api'
import { ApiError } from '../api/http/client'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { useUrlZustand, urlZahl } from '../lib/urlZustand'
import { formatCents } from '../lib/money'

const MONATE = ['Jan', 'Feb', 'Mär', 'Apr', 'Mai', 'Jun', 'Jul', 'Aug', 'Sep', 'Okt', 'Nov', 'Dez']

function formatDate(iso: string): string {
  // Reiner Kalendertag: als UTC parsen UND als UTC anzeigen, damit der Tag für
  // Betrachter westlich von Berlin nicht um einen Tag zurückrutscht.
  return new Date(iso + 'T00:00:00Z').toLocaleDateString('de-DE', { timeZone: 'UTC' })
}

export default function Auswertungen() {
  const thisYear = new Date().getFullYear()
  // WM-02 (Design-Regel 3): das Auswertungsjahr steht in der URL, damit eine
  // Jahresauswertung verlinkbar ist. Grenzen wie im Backend (2000..2100), damit
  // ein handgetipptes `?jahr=99999` auf das laufende Jahr zurueckfaellt statt
  // eine 422 der API zu erzeugen.
  const [year, setYear] = useUrlZustand('jahr', urlZahl(thisYear, { min: 2000, max: 2100 }))
  const q = useQuery({ queryKey: ['report', year], queryFn: () => reportsApi.yearly(year) })
  const r = q.data
  // Wiederkehrender Umsatz (P6) — Momentanwert, jahresunabhängig.
  const rev = useQuery({ queryKey: ['contract-summary'], queryFn: () => contractsApi.summary() })

  // Buchhaltungs-Export: Rechnungen des gewählten Jahres als CSV herunterladen.
  const [csvBusy, setCsvBusy] = useState(false)
  // Z-07: vorher try/finally OHNE catch — der Buchhaltungs-Export scheiterte lautlos.
  const [csvFehler, setCsvFehler] = useState<string | null>(null)
  async function rechnungenExportieren() {
    setCsvBusy(true)
    setCsvFehler(null)
    try {
      const blob = await invoicesApi.exportCsv(year)
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url; a.download = `rechnungen-${year}.csv`
      document.body.appendChild(a); a.click(); a.remove()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (e) {
      setCsvFehler(e instanceof ApiError ? e.message : 'Der Rechnungs-Export ist fehlgeschlagen.')
    } finally { setCsvBusy(false) }
  }

  const maxMonth = r ? Math.max(1, ...r.revenueByMonthCents) : 1
  const quote = r ? r.quotesAccepted + r.quotesRejected : 0
  const rate = quote > 0 ? Math.round((r!.quotesAccepted / quote) * 100) : null

  return (
    <section className="mx-auto max-w-4xl">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-xl font-semibold">Auswertungen</h1>
        <div className="flex items-center gap-2 text-sm">
          <button onClick={() => void rechnungenExportieren()} disabled={csvBusy}
            data-testid="rechnungen-export-csv"
            className="rounded border border-(--color-line) px-3 py-1 disabled:opacity-40">
            {csvBusy ? 'Export …' : `Rechnungen ${year} als CSV`}
          </button>
          <button onClick={() => setYear(year - 1)} aria-label="Vorjahr"
            className="rounded border border-(--color-line) px-2 py-1">←</button>
          <span className="min-w-14 text-center font-medium tabular-nums">{year}</span>
          <button onClick={() => setYear(year + 1)} disabled={year >= thisYear} aria-label="Folgejahr"
            className="rounded border border-(--color-line) px-2 py-1 disabled:opacity-40">→</button>
        </div>
      </div>
      {csvFehler !== null && (
        <p role="alert" className="mt-2 text-sm text-(--color-overdue)">{csvFehler}</p>
      )}

      {q.isPending && <div className="mt-4"><ListSkeleton rows={3} label="Auswertung wird geladen …" /></div>}
      {q.isError && (
        <div className="mt-4">
          <LoadError message="Auswertung konnte nicht geladen werden." onRetry={() => void q.refetch()} />
        </div>
      )}

      {r && (
        <>
          {/* Aktuell (Momentanwert) */}
          <h2 className="mt-5 text-sm font-semibold text-(--color-ink-muted)">Aktuell</h2>
          <div className="mt-2 grid grid-cols-1 gap-3 sm:grid-cols-3">
            <Kachel titel="Offene Posten" wert={formatCents(r.openInvoicesCents)}
              unter={`${r.openInvoicesCount} Rechnung(en)${r.overdueInvoicesCount > 0
                ? ` · ${formatCents(r.overdueInvoicesCents)} überfällig` : ''}`}
              warn={r.overdueInvoicesCount > 0} />
            <Kachel titel="Offene Angebote" wert={formatCents(r.openQuoteVolumeCents)}
              unter="versendet, noch offen" />
            <Kachel titel="Offene Mängel" wert={String(r.openDefects)}
              unter="Verkaufschancen (Ausblick)" />
          </div>

          {/* Wiederkehrender Umsatz (Wartungsverträge) — Momentanwert */}
          <h2 className="mt-6 text-sm font-semibold text-(--color-ink-muted)">Wiederkehrender Umsatz (Wartungsverträge)</h2>
          {rev.isPending && <div className="mt-2"><ListSkeleton rows={1} label="Vertragsumsatz wird geladen …" /></div>}
          {rev.isError && (
            <div className="mt-2">
              <LoadError message="Vertragsumsatz konnte nicht geladen werden." onRetry={() => void rev.refetch()} />
            </div>
          )}
          {rev.data && (
            <>
              <div className="mt-2 grid grid-cols-1 gap-3 sm:grid-cols-3">
                <Kachel titel="MRR (monatlich)" wert={formatCents(rev.data.mrrCents)}
                  unter={`${rev.data.activeCount} aktive(r) Vertrag/Verträge · netto`} />
                <Kachel titel="ARR (jährlich)" wert={formatCents(rev.data.arrCents)}
                  unter="planbarer Jahresumsatz · netto" gross />
                <Kachel titel="Läuft bald aus" wert={String(rev.data.expiring.length)}
                  unter="in den nächsten 90 Tagen" warn={rev.data.expiring.length > 0} />
              </div>
              {rev.data.expiring.length > 0 && (
                <div className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3"
                  data-testid="auswertung-auslaufende">
                  <p className="text-sm font-medium">Auslaufende Verträge</p>
                  <ul className="mt-2 divide-y divide-(--color-line)">
                    {rev.data.expiring.map((e) => (
                      <li key={e.id} className="flex items-center justify-between gap-2 py-1.5 text-sm">
                        <Link to={`/vertraege/${e.id}`} className="min-w-0 truncate hover:underline">
                          {e.number === null ? '' : `#${e.number} `}{e.customerName} · {e.title}
                        </Link>
                        <span className="shrink-0 tabular-nums text-(--color-ink-muted)">
                          {formatDate(e.endOn)}{e.autoRenew ? ' · verlängert autom.' : ' · läuft aus'}
                        </span>
                      </li>
                    ))}
                  </ul>
                </div>
              )}
            </>
          )}

          {/* Jahr */}
          <h2 className="mt-6 text-sm font-semibold text-(--color-ink-muted)">Jahr {year}</h2>
          <div className="mt-2 grid grid-cols-1 gap-3 sm:grid-cols-3">
            <Kachel titel="Umsatz (bezahlt)" wert={formatCents(r.revenuePaidCents)}
              unter="bezahlte Rechnungen" gross />
            <Kachel titel="Angebots-Erfolg" wert={rate === null ? '—' : `${rate} %`}
              unter={`${r.quotesAccepted} angenommen · ${r.quotesRejected} abgelehnt · ${r.quotesTotal} gesamt`} />
            <Kachel titel="Erledigte Wartungen" wert={String(r.protocolsCompleted)}
              unter="abgeschlossene Protokolle" />
          </div>

          {/* Umsatz je Monat */}
          <div className="mt-4 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
            <p className="text-sm font-medium">Umsatz je Monat</p>
            {r.revenuePaidCents === 0 ? (
              <p className="mt-2 text-sm text-(--color-ink-muted)">Für {year} noch kein bezahlter Umsatz erfasst.</p>
            ) : (
              <div className="mt-3 flex items-end gap-1" style={{ height: '120px' }}>
                {r.revenueByMonthCents.map((c, i) => (
                  <div key={i} className="flex flex-1 flex-col items-center justify-end gap-1"
                    title={`${MONATE[i]}: ${formatCents(c)}`}>
                    <div className="w-full rounded-t bg-(--color-accent)"
                      style={{ height: `${Math.round((c / maxMonth) * 100)}%`, minHeight: c > 0 ? '2px' : '0' }} />
                    <span className="text-2xs text-(--color-ink-muted)">{MONATE[i]}</span>
                  </div>
                ))}
              </div>
            )}
          </div>
        </>
      )}
    </section>
  )
}

function Kachel({ titel, wert, unter, warn, gross }:
  { titel: string; wert: string; unter: string; warn?: boolean; gross?: boolean }) {
  return (
    <div className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <p className="text-sm text-(--color-ink-muted)">{titel}</p>
      <p className={`mt-1 font-semibold tabular-nums ${gross ? 'text-2xl text-(--color-ok)' : 'text-xl'}`}>{wert}</p>
      <p className={`mt-1 text-xs ${warn ? 'text-(--color-overdue)' : 'text-(--color-ink-muted)'}`}>{unter}</p>
    </div>
  )
}
