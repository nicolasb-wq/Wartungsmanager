// ADR-0076 — Wartungsvertrag ansehen + Lebenszyklus (Büro): aktivieren, kündigen, jetzt abrechnen,
// Entwurf bearbeiten.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { contractsApi } from '../api'
import { ApiError } from '../api/http/client'
import { formatCents } from '../lib/money'
import ObjektKopf from '../components/ObjektKopf'
import StatusBadge from '../components/StatusBadge'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { CONTRACT_STATUS_LABEL, CONTRACT_STATUS_TONE, INTERVAL_LABEL, termLabel } from '../lib/contracts'
import { VertragForm } from './Vertraege'
import { localDay } from '../lib/plan'

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('de-DE') : '—'
}

export default function VertragDetail() {
  const { id = '' } = useParams()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['contract', id], queryFn: () => contractsApi.get(id) })
  const [bearbeiten, setBearbeiten] = useState(false)
  const [startOn, setStartOn] = useState(localDay(new Date()))   // FE-2: lokaler Tag, nicht UTC
  const [kuendigenOffen, setKuendigenOffen] = useState(false)
  const [kuendigungsnotiz, setKuendigungsnotiz] = useState('')
  const [pdfBusy, setPdfBusy] = useState(false)
  // Zweitprüfung Etappe 1 (Z-15): vorher ein bool — die gute Servermeldung wurde weggeworfen und
  // durch „Bitte erneut versuchen" ersetzt. Bei fehlendem Browser (503 „PDF-Erzeugung nicht
  // verfügbar") ist dieser Rat sachlich falsch: erneut versuchen hilft nicht, der Dienst fehlt.
  // Jetzt trägt die Anzeige den echten Grund.
  const [pdfError, setPdfError] = useState<string | null>(null)

  const invalidate = () => {
    qc.invalidateQueries({ queryKey: ['contract', id] })
    qc.invalidateQueries({ queryKey: ['contracts'] })
    qc.invalidateQueries({ queryKey: ['invoices'] })
  }
  const activate = useMutation({ mutationFn: () => contractsApi.activate(id, startOn), onSuccess: invalidate })
  const cancel = useMutation({
    mutationFn: () => contractsApi.cancel(id, kuendigungsnotiz.trim() || null),
    onSuccess: () => { setKuendigenOffen(false); invalidate() },
  })
  const billNow = useMutation({ mutationFn: () => contractsApi.billNow(id), onSuccess: invalidate })

  async function pdfLaden() {
    setPdfBusy(true); setPdfError(null)
    try {
      const blob = await contractsApi.downloadPdf(id)
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = `wartungsvertrag-${q.data?.number ?? 'entwurf'}.pdf`
      document.body.appendChild(a)
      a.click()
      a.remove()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (e) {
      setPdfError(e instanceof ApiError ? e.message : 'Das PDF konnte nicht erzeugt werden. Bitte erneut versuchen.')
    } finally {
      setPdfBusy(false)
    }
  }

  if (q.isPending) return <div className="mt-4"><ListSkeleton rows={4} label="Vertrag wird geladen …" /></div>
  if (q.isError || !q.data) return (
    <div className="mt-4"><LoadError message="Vertrag konnte nicht geladen werden." onRetry={() => void q.refetch()} /></div>
  )
  const c = q.data

  return (
    <section className="mx-auto max-w-3xl">
      <ObjektKopf
        backTo="/vertraege" backLabel="Wartungsverträge"
        title={c.number === null ? 'Wartungsvertrag (Entwurf)' : `Wartungsvertrag #${c.number}`}
        status={<StatusBadge tone={CONTRACT_STATUS_TONE[c.status]} label={CONTRACT_STATUS_LABEL[c.status]} testid="vertrag-status" />}
        subtitle={<>{c.customerName} · {c.title}</>} />

      {/* Konditionen */}
      <div className="mt-3 grid grid-cols-2 gap-x-6 gap-y-2 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3 text-sm sm:grid-cols-3">
        <Info label="Preis" value={`${formatCents(c.priceCents)} / ${INTERVAL_LABEL[c.billingInterval]}`} />
        {c.discountPercent > 0 && (
          <Info label="Rabatt" value={`${c.discountPercent} % → ${formatCents(c.effectivePriceCents)} / ${INTERVAL_LABEL[c.billingInterval]}`} />
        )}
        <Info label="Laufzeit" value={termLabel(c.termMonths)} />
        <Info label="MwSt" value={c.smallBusiness ? 'Kleinunternehmer' : `${c.taxRatePercent} %`} />
        <Info label="Start" value={formatDate(c.startOn)} />
        <Info label="Ende" value={formatDate(c.endOn)} />
        <Info label="Nächste Abrechnung" value={formatDate(c.nextInvoiceOn)} />
        <Info label="Auto-Verlängerung" value={c.autoRenew
          ? (c.priceIndexPercent > 0 ? `ja (+${c.priceIndexPercent} % je Verlängerung)` : 'ja')
          : 'nein'} />
        <Info label="Kündigungsfrist" value={`${c.noticePeriodDays} Tage`} />
        <Info label="Zuletzt abgerechnet" value={formatDate(c.lastInvoicedOn)} />
        {c.cancelledOn && <Info label="Gekündigt am" value={formatDate(c.cancelledOn)} />}
      </div>
      {c.notes && <p className="mt-3 text-sm text-(--color-ink-muted)">{c.notes}</p>}

      {/* Aktionen je Status */}
      <div className="mt-4 flex flex-wrap items-center gap-2">
        {c.status === 'draft' && (
          <>
            <button onClick={() => setBearbeiten(true)}
              className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium">Bearbeiten</button>
            <label className="flex items-center gap-2 text-sm text-(--color-ink-muted)">
              Start
              <input type="date" value={startOn} onChange={(e) => setStartOn(e.target.value)}
                aria-label="Startdatum"
                className="rounded border border-(--color-line) bg-(--color-surface) px-2 py-1.5 text-sm" />
            </label>
            <button onClick={() => activate.mutate()} disabled={activate.isPending} data-testid="vertrag-aktivieren"
              className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
              {activate.isPending ? 'Aktiviert …' : 'Aktivieren'}
            </button>
            <button onClick={() => setKuendigenOffen(true)}
              className="rounded border border-(--color-warn) px-3 py-2 text-sm font-medium text-(--color-warn)">Verwerfen</button>
          </>
        )}
        {c.status === 'active' && (
          <>
            <button onClick={() => billNow.mutate()} disabled={billNow.isPending || c.nextInvoiceOn === null}
              data-testid="vertrag-abrechnen"
              className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
              {billNow.isPending ? 'Rechnet ab …' : 'Jetzt abrechnen'}
            </button>
            <button onClick={() => setKuendigenOffen(true)}
              className="rounded border border-(--color-warn) px-3 py-2 text-sm font-medium text-(--color-warn)">Kündigen</button>
          </>
        )}
        <button onClick={pdfLaden} disabled={pdfBusy} data-testid="vertrag-pdf"
          className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium disabled:opacity-40">
          {pdfBusy ? 'PDF wird erzeugt …' : 'PDF herunterladen'}
        </button>
      </div>
      {pdfError !== null && <p role="alert" className="mt-2 text-sm text-(--color-overdue)">{pdfError}</p>}
      {billNow.isSuccess && !billNow.isPending && (
        // Den FRISCHEN Wert aus dem Mutations-Ergebnis lesen, nicht `c.nextInvoiceOn`:
        // letzteres ist bis zum Refetch noch der Vor-Abrechnungs-Wert und zeigte
        // sonst das gerade abgerechnete Datum als „nächste Abrechnung".
        <p role="status" className="mt-2 text-sm text-(--color-ok)">Rechnung erstellt ✓ Nächste Abrechnung: {formatDate(billNow.data.nextInvoiceOn)}</p>
      )}
      {/* Zweitprüfung Etappe 1 (Z-17): `find(Boolean)` über drei Fehlerobjekte nahm immer den
          ERSTEN, der gesetzt war — React Query behält error aber bis zum nächsten Erfolg DIESER
          Mutation. Ein alter „Aktivieren"-Fehler überdeckte damit dauerhaft jeden späteren Fehler
          von „Jetzt abrechnen" oder „Kündigen": der Nutzer las eine Meldung, die zu seiner Aktion
          nicht gehörte. Jetzt gewinnt die ZULETZT angestoßene Mutation (submittedAt). */}
      {(activate.isError || billNow.isError || cancel.isError) && (() => {
        const neuester = [activate, billNow, cancel]
          .filter((m) => m.isError)
          .sort((a, b) => b.submittedAt - a.submittedAt)[0]
        return (
          <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
            {neuester.error instanceof ApiError ? neuester.error.message : 'Aktion fehlgeschlagen.'}
          </p>
        )
      })()}

      {kuendigenOffen && (
        <div className="mt-3 rounded-lg border border-(--color-warn) bg-(--color-surface-raised) p-3">
          <p className="text-sm font-medium">{c.status === 'draft' ? 'Entwurf verwerfen' : 'Vertrag kündigen'}</p>
          <label className="mt-2 block text-sm text-(--color-ink-muted)">Notiz (optional)
            <input value={kuendigungsnotiz} onChange={(e) => setKuendigungsnotiz(e.target.value)}
              className="mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
          </label>
          <div className="mt-2 flex gap-2">
            <button onClick={() => cancel.mutate()} disabled={cancel.isPending} data-testid="vertrag-kuendigen-bestaetigen"
              className="rounded bg-(--color-warn) px-3 py-2 text-sm font-medium text-(--color-on-strong) disabled:opacity-40">
              {cancel.isPending ? 'Wird gekündigt …' : c.status === 'draft' ? 'Verwerfen' : 'Kündigen'}
            </button>
            <button onClick={() => setKuendigenOffen(false)}
              className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
          </div>
        </div>
      )}

      {/* Anlagen-Abdeckung (P7) */}
      <VertragAnlagen contractId={id} />

      {bearbeiten && (
        <VertragForm initial={c} onClose={() => setBearbeiten(false)} onSaved={invalidate} />
      )}
    </section>
  )
}

/** P7 — welche Anlagen des Kunden deckt der Vertrag ab; zuordnen + Wartungspläne erzeugen. */
function VertragAnlagen({ contractId }: { contractId: string }) {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['contract-assets', contractId], queryFn: () => contractsApi.assets(contractId) })
  const setAssets = useMutation({
    mutationFn: (ids: string[]) => contractsApi.setAssets(contractId, ids),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['contract-assets', contractId] }),
  })
  const genPlans = useMutation({
    mutationFn: () => contractsApi.generatePlans(contractId),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['contract-assets', contractId] }),
  })

  const rows = q.data ?? []
  const toggle = (assetId: string, on: boolean) => {
    const current = rows.filter((r) => r.inContract).map((r) => r.assetId)
    const next = on ? [...current, assetId] : current.filter((a) => a !== assetId)
    setAssets.mutate(next)
  }
  const abgedeckt = rows.filter((r) => r.inContract)
  const ohnePlan = abgedeckt.filter((r) => !r.hasActivePlan).length

  return (
    <div className="mt-6" data-testid="vertrag-anlagen">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-sm font-semibold text-(--color-ink-muted)">Abgedeckte Anlagen</h2>
        {ohnePlan > 0 && (
          <button onClick={() => genPlans.mutate()} disabled={genPlans.isPending} data-testid="vertrag-plaene-erzeugen"
            className="rounded border border-(--color-line) px-3 py-1.5 text-sm font-medium disabled:opacity-40">
            {genPlans.isPending ? 'Erzeugt …' : `Wartungspläne erzeugen (${ohnePlan})`}
          </button>
        )}
      </div>

      {q.isPending && <p role="status" className="mt-2 text-sm text-(--color-ink-muted)">Lädt …</p>}
      {q.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-warn)">
          Anlagen konnten nicht geladen werden.{' '}
          <button onClick={() => q.refetch()} className="underline">Erneut versuchen</button>
        </p>
      )}
      {q.data && rows.length === 0 && (
        <p className="mt-2 text-sm text-(--color-ink-muted)">Für diesen Kunden sind keine Anlagen erfasst.</p>
      )}
      {rows.length > 0 && (
        <ul className="mt-2 divide-y divide-(--color-line) rounded-lg border border-(--color-line) bg-(--color-surface-raised)">
          {rows.map((r) => (
            <li key={r.assetId} className="flex items-center justify-between gap-3 p-2.5 text-sm">
              <label className="flex min-w-0 items-center gap-2">
                <input type="checkbox" checked={r.inContract} disabled={setAssets.isPending}
                  onChange={(e) => toggle(r.assetId, e.target.checked)}
                  aria-label={`${r.label} abdecken`} />
                <span className="min-w-0 truncate">{r.label} <span className="text-(--color-ink-muted)">· {r.propertyLabel}</span></span>
              </label>
              {r.inContract && (
                <span className={`shrink-0 text-xs ${r.hasActivePlan ? 'text-(--color-ok)' : 'text-(--color-ink-muted)'}`}>
                  {r.hasActivePlan ? 'Wartungsplan aktiv' : 'kein Plan'}
                </span>
              )}
            </li>
          ))}
        </ul>
      )}
      {genPlans.isSuccess && genPlans.data.created > 0 && (
        <p role="status" className="mt-2 text-sm text-(--color-ok)">{genPlans.data.created} Wartungsplan/-pläne erzeugt ✓</p>
      )}
      {(setAssets.isError || genPlans.isError) && (
        <p role="alert" className="mt-2 text-sm text-(--color-overdue)" data-testid="vertrag-anlagen-fehler">
          {[setAssets.error, genPlans.error].find(Boolean) instanceof ApiError
            ? ([setAssets.error, genPlans.error].find(Boolean) as ApiError).message
            : 'Aktion fehlgeschlagen — bitte erneut versuchen.'}
        </p>
      )}
    </div>
  )
}

function Info({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <span className="block text-xs text-(--color-ink-muted)">{label}</span>
      <span className="tabular-nums">{value}</span>
    </div>
  )
}
