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
import { CONTRACT_STATUS_LABEL, CONTRACT_STATUS_TONE, INTERVAL_LABEL, termLabel } from '../lib/contracts'
import { VertragForm } from './Vertraege'

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('de-DE') : '—'
}

export default function VertragDetail() {
  const { id = '' } = useParams()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['contract', id], queryFn: () => contractsApi.get(id) })
  const [bearbeiten, setBearbeiten] = useState(false)
  const [startOn, setStartOn] = useState(new Date().toISOString().slice(0, 10))
  const [kuendigenOffen, setKuendigenOffen] = useState(false)
  const [kuendigungsnotiz, setKuendigungsnotiz] = useState('')
  const [pdfBusy, setPdfBusy] = useState(false)
  const [pdfError, setPdfError] = useState(false)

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
    setPdfBusy(true); setPdfError(false)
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
    } catch {
      setPdfError(true)
    } finally {
      setPdfBusy(false)
    }
  }

  if (q.isPending) return <p role="status" className="mt-4 text-(--color-ink-muted)">Lädt …</p>
  if (q.isError || !q.data) return <p role="alert" className="mt-4 text-sm text-(--color-warn)">Vertrag nicht gefunden.</p>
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
        <Info label="Laufzeit" value={termLabel(c.termMonths)} />
        <Info label="MwSt" value={c.smallBusiness ? 'Kleinunternehmer' : `${c.taxRatePercent} %`} />
        <Info label="Start" value={formatDate(c.startOn)} />
        <Info label="Ende" value={formatDate(c.endOn)} />
        <Info label="Nächste Abrechnung" value={formatDate(c.nextInvoiceOn)} />
        <Info label="Auto-Verlängerung" value={c.autoRenew ? 'ja' : 'nein'} />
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
      {pdfError && <p role="alert" className="mt-2 text-sm text-(--color-overdue)">PDF konnte nicht erstellt werden.</p>}
      {billNow.isSuccess && !billNow.isPending && (
        <p role="status" className="mt-2 text-sm text-(--color-ok)">Rechnung erstellt ✓ Nächste Abrechnung: {formatDate(c.nextInvoiceOn)}</p>
      )}
      {(activate.isError || billNow.isError || cancel.isError) && (
        <p role="alert" className="mt-2 text-sm text-(--color-overdue)">
          {[activate.error, billNow.error, cancel.error].find(Boolean) instanceof ApiError
            ? ([activate.error, billNow.error, cancel.error].find(Boolean) as ApiError).message
            : 'Aktion fehlgeschlagen.'}
        </p>
      )}

      {kuendigenOffen && (
        <div className="mt-3 rounded-lg border border-(--color-warn) bg-(--color-surface-raised) p-3">
          <p className="text-sm font-medium">{c.status === 'draft' ? 'Entwurf verwerfen' : 'Vertrag kündigen'}</p>
          <label className="mt-2 block text-sm text-(--color-ink-muted)">Notiz (optional)
            <input value={kuendigungsnotiz} onChange={(e) => setKuendigungsnotiz(e.target.value)}
              className="mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
          </label>
          <div className="mt-2 flex gap-2">
            <button onClick={() => cancel.mutate()} disabled={cancel.isPending} data-testid="vertrag-kuendigen-bestaetigen"
              className="rounded bg-(--color-warn) px-3 py-2 text-sm font-medium text-white disabled:opacity-40">
              {cancel.isPending ? 'Wird gekündigt …' : c.status === 'draft' ? 'Verwerfen' : 'Kündigen'}
            </button>
            <button onClick={() => setKuendigenOffen(false)}
              className="rounded border border-(--color-line) px-3 py-2 text-sm">Abbrechen</button>
          </div>
        </div>
      )}

      {bearbeiten && (
        <VertragForm initial={c} onClose={() => setBearbeiten(false)} onSaved={invalidate} />
      )}
    </section>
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
