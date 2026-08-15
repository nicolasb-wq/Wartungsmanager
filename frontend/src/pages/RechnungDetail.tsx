// D2 (ADR-0063) — Rechnung ansehen/bearbeiten (Büro-only). Positionen editierbar solange
// „Entwurf"; Summen live; Statuswechsel per Knopf (Nummer/Fälligkeit bei „gestellt",
// Zahldatum bei „bezahlt"). Kein PDF (Folge D2b).
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { useParams } from 'react-router-dom'
import { invoicesApi } from '../api'
import { ApiError } from '../api/http/client'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { formatCents, grossCents, parseEuroToCents, subtotalCents, taxCents } from '../lib/money'
import type { InvoiceStatus, MaterialRow } from '../api/types'
import { INVOICE_STATUS_LABEL } from './Rechnungen'
import StatusBadge from '../components/StatusBadge'
import { INVOICE_TONE } from '../lib/statusBadge'
import MaterialPicker from '../components/MaterialPicker'
import ObjektKopf from '../components/ObjektKopf'
import SendDocumentDialog from '../components/SendDocumentDialog'
import SendReminderDialog from '../components/SendReminderDialog'
import ZahlungenSektion from '../components/ZahlungenSektion'
import { defaultInvoiceEmail } from '../lib/documentEmail'
import {
  defaultReminderEmail, dunningFeeCents, dunningStageLabel, isOverdue, nextDunningLevel,
} from '../lib/dunning'
import { useAuth } from '../auth/AuthContext'

// `id` ist ein reiner CLIENT-Schlüssel (nicht an den Server gesendet) für ein STABILES
// React-`key`. Vorher waren die Zeilen index-keyed; beim Entfernen einer mittleren Zeile
// rückten die Indizes nach und React band die Eingabefelder falsch zu — Cursor/Fokus und
// halb getippte Beträge sprangen auf die Nachbarzeile. Ein stabiler Schlüssel behebt das.
interface EditLine { id: string; description: string; quantityInput: string; priceInput: string; sourceMaterialId: string | null }

const NEXT: Record<InvoiceStatus, { to: InvoiceStatus; label: string; danger?: boolean }[]> = {
  // „Als bezahlt" läuft ab jetzt über die Zahlungs-Sektion (Teil-/Vollzahlung) — hier nur Stellen/Storno.
  draft: [{ to: 'issued', label: 'Rechnung stellen' }, { to: 'cancelled', label: 'Verwerfen', danger: true }],
  issued: [{ to: 'cancelled', label: 'Stornieren', danger: true }],
  paid: [],
  cancelled: [],
}

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('de-DE') : '—'
}

export default function RechnungDetail() {
  const { id = '' } = useParams()
  const qc = useQueryClient()
  const { me } = useAuth()
  const q = useQuery({ queryKey: ['invoice', id], queryFn: () => invoicesApi.get(id) })

  const [title, setTitle] = useState('')
  const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<EditLine[]>([])
  const [pickerOpen, setPickerOpen] = useState(false)
  const [emailOpen, setEmailOpen] = useState(false)
  const [mahnOpen, setMahnOpen] = useState(false)

  useEffect(() => {
    if (!q.data) return
    numberRef.current = q.data.number
    setTitle(q.data.title ?? '')
    setNotes(q.data.notes ?? '')
    setLines(q.data.lines.map((l) => ({
      id: crypto.randomUUID(),
      description: l.description,
      quantityInput: String(l.quantity).replace('.', ','),
      priceInput: (l.unitPriceCents / 100).toFixed(2).replace('.', ','),
      sourceMaterialId: l.sourceMaterialId,
    })))
  }, [q.data])

  const isDraft = q.data?.status === 'draft'

  const parsed = lines.map((l) => ({
    quantity: Number(l.quantityInput.replace(',', '.')) || 0,
    unitPriceCents: parseEuroToCents(l.priceInput) ?? 0,
  }))
  const sub = subtotalCents(parsed)
  const rate = q.data?.taxRatePercent ?? 0
  const small = q.data?.smallBusiness ?? false

  const save = useMutation({
    mutationFn: () => invoicesApi.update(id, {
      title: title.trim() || undefined, notes: notes.trim() || undefined,
      lines: lines
        .filter((l) => l.description.trim() !== '')
        .map((l) => ({
          description: l.description.trim(),
          quantity: Number(l.quantityInput.replace(',', '.')) || 0,
          unitPriceCents: parseEuroToCents(l.priceInput) ?? 0,
          sourceMaterialId: l.sourceMaterialId,
        })),
    }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['invoice', id] }),
  })
  const status = useMutation({
    mutationFn: (to: InvoiceStatus) => invoicesApi.setStatus(id, to),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['invoice', id] }); qc.invalidateQueries({ queryKey: ['invoices'] }) },
  })

  // D2b — PDF laden (Bearer-Header) und als Datei anbieten.
  const [pdfBusy, setPdfBusy] = useState(false)
  // Zweitprüfung Etappe 1 (Z-15): vorher ein bool — die gute Servermeldung wurde weggeworfen und
  // durch „Bitte erneut versuchen" ersetzt. Bei fehlendem Browser (503 „PDF-Erzeugung nicht
  // verfügbar") ist dieser Rat sachlich falsch: erneut versuchen hilft nicht, der Dienst fehlt.
  // Jetzt trägt die Anzeige den echten Grund.
  const [pdfError, setPdfError] = useState<string | null>(null)
  const numberRef = useRef<number | null>(null)
  async function pdfLaden() {
    setPdfBusy(true); setPdfError(null)
    try {
      const blob = await invoicesApi.downloadPdf(id)
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = `rechnung-${numberRef.current ?? 'entwurf'}.pdf`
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

  const invalidLine = lines.some((l) =>
    l.description.trim() !== '' &&
    (!(Number(l.quantityInput.replace(',', '.')) > 0) || parseEuroToCents(l.priceInput) === null))

  if (q.isPending) return <div className="mt-4"><ListSkeleton rows={4} label="Rechnung wird geladen …" /></div>
  if (q.isError) return (
    <div className="mt-4"><LoadError message="Rechnung konnte nicht geladen werden." onRetry={() => void q.refetch()} /></div>
  )
  if (!q.data) return <p role="alert" className="mt-4 text-sm text-(--color-warn)">Rechnung nicht gefunden.</p>
  const d = q.data

  // Mahnwesen: mahnbar, sobald gestellt + überfällig. Nächste Stufe + Gebühr für Knopf/Dialog vorab.
  const overdue = isOverdue(d.status, d.dueOn)
  const nextLevel = nextDunningLevel(d.reminderLevel)
  const nextFee = dunningFeeCents(nextLevel, d.orgReminderFeeCents)
  // Z2-6: Gemahnt wird die OFFENE Forderung (Rechnung + neue Mahngebühr − bereits gezahlt), nicht
  // der volle Bruttobetrag. paidCents (Roh-Summe) statt d.openCents, weil openCents die AKTUELLE
  // Gebühr enthält, hier aber schon auf die nächste Stufe (nextFee) eskaliert wird.
  const nextTotal = Math.max(0, d.grossCents + nextFee - d.paidCents)
  const mahnDefault = defaultReminderEmail({
    orgName: me?.orgName ?? '', number: d.number, level: nextLevel,
    grossCents: d.grossCents, feeCents: nextFee, paidCents: d.paidCents, dueOn: d.dueOn,
  })

  return (
    <section className="mx-auto max-w-3xl">
      <ObjektKopf
        backTo="/rechnungen" backLabel="Rechnungen"
        title={d.number === null ? 'Rechnung (Entwurf)' : `Rechnung #${d.number}`}
        status={<StatusBadge tone={INVOICE_TONE[d.status]} label={INVOICE_STATUS_LABEL[d.status]} testid="rechnung-status" />}
        subtitle={<>
          {d.customerName}{d.smallBusiness ? ' · Kleinunternehmer (keine MwSt)' : ` · MwSt ${d.taxRatePercent}%`}
          {d.sourceQuoteId && ' · aus Angebot'}
        </>} />

      {/* Zahlungs-/Datumsangaben, sobald gestellt */}
      {d.status !== 'draft' && (
        <div className="mt-3 grid grid-cols-2 gap-x-6 gap-y-1 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3 text-sm sm:grid-cols-3">
          <Info label="Rechnungsdatum" value={formatDate(d.issuedOn)} />
          <Info label={`Fällig (${d.paymentTermDays} T.)`} value={formatDate(d.dueOn)} />
          <Info label="Bezahlt am" value={formatDate(d.paidOn)} />
          {d.reminderLevel > 0 && (
            <Info label="Gemahnt"
              value={`${dunningStageLabel(d.reminderLevel)}${d.lastRemindedOn ? ' · ' + formatDate(d.lastRemindedOn) : ''}`} />
          )}
          {d.reminderFeeCents > 0 && <Info label="Mahngebühr" value={formatCents(d.reminderFeeCents)} />}
        </div>
      )}

      {/* Überfällig-Hinweis: mahnbar */}
      {overdue && (
        <p role="status" className="mt-3 rounded-lg border border-(--color-overdue) bg-(--color-surface-raised) px-3 py-2 text-sm text-(--color-overdue)">
          Überfällig seit {formatDate(d.dueOn)}. Nächster Schritt: {dunningStageLabel(nextLevel)}
          {nextFee > 0 ? ` (Mahngebühr ${formatCents(nextFee)})` : ' (gebührenfrei)'}.
        </p>
      )}

      <label className="mt-4 block text-sm text-(--color-ink-muted)">
        Betreff
        <input value={title} onChange={(e) => setTitle(e.target.value)} disabled={!isDraft}
          placeholder="z. B. Reparatur Wärmetauscher"
          className="mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm disabled:opacity-60" />
      </label>

      <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line)">
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
              <th className="p-2 font-medium">Beschreibung</th>
              <th className="p-2 font-medium">Menge</th>
              <th className="p-2 font-medium">Einzel (netto)</th>
              <th className="p-2 text-right font-medium">Summe</th>
              {isDraft && <th className="p-2"></th>}
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => {
              const cents = Math.round((Number(l.quantityInput.replace(',', '.')) || 0) * (parseEuroToCents(l.priceInput) ?? 0))
              const set = (patch: Partial<EditLine>) => setLines((xs) => xs.map((x, j) => j === i ? { ...x, ...patch } : x))
              return (
                <tr key={l.id} className="border-b border-(--color-line) last:border-0 align-top">
                  <td className="p-1.5">
                    <input value={l.description} onChange={(e) => set({ description: e.target.value })} disabled={!isDraft}
                      aria-label={`Beschreibung Position ${i + 1}`}
                      className="w-full rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-sm disabled:opacity-60" />
                  </td>
                  <td className="p-1.5">
                    <input value={l.quantityInput} onChange={(e) => set({ quantityInput: e.target.value })} disabled={!isDraft}
                      inputMode="decimal" aria-label={`Menge Position ${i + 1}`}
                      className="w-16 rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-sm disabled:opacity-60" />
                  </td>
                  <td className="p-1.5">
                    <input value={l.priceInput} onChange={(e) => set({ priceInput: e.target.value })} disabled={!isDraft}
                      inputMode="decimal" aria-label={`Einzelpreis Position ${i + 1}`} placeholder="0,00"
                      className="w-20 rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-sm disabled:opacity-60" />
                  </td>
                  <td className="p-1.5 text-right tabular-nums">{formatCents(cents)}</td>
                  {isDraft && (
                    <td className="p-1.5">
                      <button onClick={() => setLines((xs) => xs.filter((_, j) => j !== i))}
                        aria-label={`Position ${i + 1} entfernen`}
                        className="text-xs text-(--color-warn) hover:underline">Entfernen</button>
                    </td>
                  )}
                </tr>
              )
            })}
            {lines.length === 0 && (
              <tr><td colSpan={isDraft ? 5 : 4} className="p-2 text-(--color-ink-muted)">Keine Positionen.</td></tr>
            )}
          </tbody>
        </table>
      </div>

      {isDraft && (
        <div className="mt-2 flex flex-wrap gap-2">
          <button onClick={() => setLines((xs) => [...xs, { id: crypto.randomUUID(), description: '', quantityInput: '1', priceInput: '', sourceMaterialId: null }])}
            className="rounded border border-(--color-line) px-3 py-1.5 text-sm">+ Position</button>
          <button onClick={() => setPickerOpen((v) => !v)}
            className="rounded border border-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent)">
            + Material aus Lager
          </button>
        </div>
      )}
      {isDraft && pickerOpen && (
        <MaterialPicker onClose={() => setPickerOpen(false)} onPick={(m: MaterialRow) => {
          setLines((xs) => [...xs, {
            id: crypto.randomUUID(), description: m.name, quantityInput: '1',
            priceInput: (m.salePriceCents / 100).toFixed(2).replace('.', ','),
            sourceMaterialId: m.id,
          }])
          setPickerOpen(false)
        }} />
      )}
      {isDraft && lines.some((l) => l.sourceMaterialId) && (
        <p className="mt-2 text-xs text-(--color-ink-muted)">
          Material-Positionen buchen beim „Rechnung stellen" automatisch einen Lager-Abgang.
        </p>
      )}

      <div className="mt-4 ml-auto max-w-xs space-y-1 text-sm">
        <Row label="Netto" value={formatCents(sub)} />
        {!small && <Row label={`MwSt ${rate}%`} value={formatCents(taxCents(sub, rate, small))} />}
        <div className="border-t border-(--color-line) pt-1">
          <Row label="Gesamt (brutto)" value={formatCents(grossCents(sub, rate, small))} bold />
        </div>
      </div>

      <label className="mt-4 block text-sm text-(--color-ink-muted)">
        Notiz (z. B. Zahlungshinweis)
        <textarea value={notes} onChange={(e) => setNotes(e.target.value)} disabled={!isDraft} rows={2}
          className="mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm disabled:opacity-60" />
      </label>

      <div className="mt-4 flex flex-wrap items-center gap-2">
        {isDraft && (
          <button onClick={() => save.mutate()} disabled={save.isPending || invalidLine}
            className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
            {save.isPending ? 'Speichert …' : 'Speichern'}
          </button>
        )}
        {save.isSuccess && !save.isPending && <span role="status" className="text-sm text-(--color-ok)">Gespeichert ✓</span>}
        {invalidLine && <span className="text-sm text-(--color-warn)">Menge &gt; 0 und gültiger Preis je Position nötig.</span>}

        <span className="ml-auto flex flex-wrap gap-2">
          <button onClick={() => void pdfLaden()} disabled={pdfBusy}
            className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium disabled:opacity-40">
            {pdfBusy ? 'PDF wird erzeugt …' : 'PDF herunterladen'}
          </button>
          <button onClick={() => setEmailOpen((o) => !o)}
            className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium">
            Per E-Mail senden
          </button>
          {overdue && (
            <button onClick={() => setMahnOpen((o) => !o)} data-testid="rechnung-mahnen"
              className="rounded border border-(--color-overdue) px-3 py-2 text-sm font-medium text-(--color-overdue)">
              {dunningStageLabel(nextLevel)} senden
            </button>
          )}
          {NEXT[d.status].map((t) => (
            <button key={t.to} onClick={() => status.mutate(t.to)} disabled={status.isPending}
              className={`rounded border px-3 py-2 text-sm font-medium disabled:opacity-40 ${
                t.danger ? 'border-(--color-warn) text-(--color-warn)' : 'border-(--color-line)'}`}>
              {t.label}
            </button>
          ))}
        </span>
      </div>
      {pdfError !== null && (
        <p role="alert" className="mt-2 text-sm text-(--color-warn)">{pdfError}</p>
      )}
      {emailOpen && (
        <SendDocumentDialog
          defaultTo={d.customerEmail ?? ''}
          defaultSubject={defaultInvoiceEmail(me?.orgName ?? '', d.number).subject}
          defaultBody={defaultInvoiceEmail(me?.orgName ?? '', d.number).body}
          onSend={(input) => invoicesApi.sendEmail(id, input)}
          onClose={() => setEmailOpen(false)} />
      )}
      {mahnOpen && overdue && (
        <SendReminderDialog
          stageLabel={dunningStageLabel(nextLevel)}
          grossCents={d.grossCents} feeCents={nextFee} totalCents={nextTotal}
          defaultTo={d.customerEmail ?? ''}
          defaultSubject={mahnDefault.subject}
          defaultBody={mahnDefault.body}
          onSend={(input) => invoicesApi.sendReminder(id, input)}
          onSent={() => { qc.invalidateQueries({ queryKey: ['invoice', id] }); qc.invalidateQueries({ queryKey: ['invoices'] }) }}
          onClose={() => setMahnOpen(false)} />
      )}

      {/* Zahlungen (ADR-0071) — nur für gestellte/bezahlte Rechnungen (Entwurf/Storno haben keine). */}
      {d.status !== 'draft' && d.status !== 'cancelled' && <ZahlungenSektion d={d} />}
      {d.status === 'draft' && (
        <p className="mt-2 text-xs text-(--color-ink-muted)">
          Das PDF trägt im Entwurf sichtbar „ENTWURF" — erst nach „Rechnung stellen" ist es ohne
          diesen Hinweis (und trägt Nummer, Datum und Fälligkeit).
        </p>
      )}
      {status.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-warn)">
          {status.error instanceof ApiError ? status.error.message : 'Statuswechsel fehlgeschlagen.'}
        </p>
      )}
    </section>
  )
}

function Row({ label, value, bold }: { label: string; value: string; bold?: boolean }) {
  return (
    <div className={`flex justify-between ${bold ? 'font-semibold' : 'text-(--color-ink-muted)'}`}>
      <span>{label}</span><span className="tabular-nums">{value}</span>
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
