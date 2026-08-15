// D1 (ADR-0060) — Angebot ansehen/bearbeiten (Büro-only). Positionen (Menge × Einzelpreis)
// editierbar solange „Entwurf"; Summen live; Statuswechsel per Knopf. Kein PDF (Folge D1b).
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { invoicesApi, quotesApi } from '../api'
import { ApiError } from '../api/http/client'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { formatCents, grossCents, parseEuroToCents, subtotalCents, taxCents } from '../lib/money'
import type { QuoteStatus, MaterialRow } from '../api/types'
import { QUOTE_STATUS_LABEL } from './Angebote'
import StatusBadge from '../components/StatusBadge'
import { QUOTE_TONE } from '../lib/statusBadge'
import MaterialPicker from '../components/MaterialPicker'
import ObjektKopf from '../components/ObjektKopf'
import SendDocumentDialog from '../components/SendDocumentDialog'
import { defaultQuoteEmail } from '../lib/documentEmail'
import { useAuth } from '../auth/AuthContext'

// `id` ist ein reiner CLIENT-Schlüssel (nicht an den Server gesendet) für ein STABILES
// React-`key`. Vorher index-keyed: beim Entfernen einer mittleren Zeile rückten die Indizes
// nach und React band die Eingabefelder falsch zu — Cursor/Fokus und halb getippte Beträge
// sprangen auf die Nachbarzeile.
interface EditLine { id: string; description: string; quantityInput: string; priceInput: string }

const NEXT: Record<QuoteStatus, { to: QuoteStatus; label: string }[]> = {
  draft: [{ to: 'sent', label: 'Als gesendet markieren' }],
  sent: [{ to: 'accepted', label: 'Angenommen' }, { to: 'rejected', label: 'Abgelehnt' }, { to: 'draft', label: 'Zurück zu Entwurf' }],
  accepted: [],
  rejected: [{ to: 'draft', label: 'Wieder als Entwurf' }],
}

export default function AngebotDetail() {
  const { id = '' } = useParams()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const { me } = useAuth()
  const q = useQuery({ queryKey: ['quote', id], queryFn: () => quotesApi.get(id) })

  const [title, setTitle] = useState('')
  const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<EditLine[]>([])
  const [pickerOpen, setPickerOpen] = useState(false)
  const [emailOpen, setEmailOpen] = useState(false)

  // Serverstand in den Editor spiegeln, sobald geladen/geändert.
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
    })))
  }, [q.data])

  const isDraft = q.data?.status === 'draft'

  // Live-Summen aus dem Editor (parst Eingaben; ungültige zählen als 0).
  const parsed = lines.map((l) => ({
    quantity: Number(l.quantityInput.replace(',', '.')) || 0,
    unitPriceCents: parseEuroToCents(l.priceInput) ?? 0,
  }))
  const sub = subtotalCents(parsed)
  const rate = q.data?.taxRatePercent ?? 0
  const small = q.data?.smallBusiness ?? false

  const save = useMutation({
    mutationFn: () => quotesApi.update(id, {
      title: title.trim() || undefined, notes: notes.trim() || undefined,
      lines: lines
        .filter((l) => l.description.trim() !== '')
        .map((l) => ({
          description: l.description.trim(),
          quantity: Number(l.quantityInput.replace(',', '.')) || 0,
          unitPriceCents: parseEuroToCents(l.priceInput) ?? 0,
        })),
    }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['quote', id] }),
  })
  const status = useMutation({
    mutationFn: (to: QuoteStatus) => quotesApi.setStatus(id, to),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['quote', id] }); qc.invalidateQueries({ queryKey: ['quotes'] }) },
  })
  // D2 (ADR-0063): aus einem angenommenen Angebot eine Rechnung erzeugen (Positionen übernommen).
  const createInvoice = useMutation({
    mutationFn: () => invoicesApi.create({ sourceQuoteId: id }),
    onSuccess: (inv) => { qc.invalidateQueries({ queryKey: ['invoices'] }); navigate(`/rechnungen/${inv.id}`) },
  })

  // D1b — PDF laden (Bearer-Header) und als Datei anbieten (Object-URL, wie Protokoll).
  const [pdfBusy, setPdfBusy] = useState(false)
  // Zweitprüfung Etappe 1 (Z-15): vorher ein bool — die gute Servermeldung wurde weggeworfen und
  // durch „Bitte erneut versuchen" ersetzt. Bei fehlendem Browser (503 „PDF-Erzeugung nicht
  // verfügbar") ist dieser Rat sachlich falsch: erneut versuchen hilft nicht, der Dienst fehlt.
  // Jetzt trägt die Anzeige den echten Grund.
  const [pdfError, setPdfError] = useState<string | null>(null)
  const numberRef = useRef(0)
  async function pdfLaden() {
    setPdfBusy(true); setPdfError(null)
    try {
      const blob = await quotesApi.downloadPdf(id)
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = `angebot-${numberRef.current || id}.pdf`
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

  if (q.isPending) return <div className="mt-4"><ListSkeleton rows={4} label="Angebot wird geladen …" /></div>
  if (q.isError) return (
    <div className="mt-4"><LoadError message="Angebot konnte nicht geladen werden." onRetry={() => void q.refetch()} /></div>
  )
  if (!q.data) return <p role="alert" className="mt-4 text-sm text-(--color-warn)">Angebot nicht gefunden.</p>
  const d = q.data

  return (
    <section className="mx-auto max-w-3xl">
      <ObjektKopf
        backTo="/angebote" backLabel="Angebote"
        title={`Angebot #${d.number}`}
        status={<StatusBadge tone={QUOTE_TONE[d.status]} label={QUOTE_STATUS_LABEL[d.status]} testid="angebot-status" />}
        subtitle={<>{d.customerName}{d.smallBusiness ? ' · Kleinunternehmer (keine MwSt)' : ` · MwSt ${d.taxRatePercent}%`}</>} />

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
          <button onClick={() => setLines((xs) => [...xs, { id: crypto.randomUUID(), description: '', quantityInput: '1', priceInput: '' }])}
            className="rounded border border-(--color-line) px-3 py-1.5 text-sm">+ Position</button>
          <button onClick={() => setPickerOpen((v) => !v)}
            className="rounded border border-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent)">
            + Material aus Lager
          </button>
        </div>
      )}
      {isDraft && pickerOpen && (
        <MaterialPicker onClose={() => setPickerOpen(false)} onPick={(m: MaterialRow) => {
          // Angebot: nur Beschreibung + Verkaufspreis übernehmen (kein Lager-Abgang — ein Angebot
          // verbraucht nichts; der Abgang bucht erst auf der Rechnung, D3b).
          setLines((xs) => [...xs, {
            id: crypto.randomUUID(), description: m.name, quantityInput: '1',
            priceInput: (m.salePriceCents / 100).toFixed(2).replace('.', ','),
          }])
          setPickerOpen(false)
        }} />
      )}

      {/* Summen */}
      <div className="mt-4 ml-auto max-w-xs space-y-1 text-sm">
        <Row label="Netto" value={formatCents(sub)} />
        {!small && <Row label={`MwSt ${rate}%`} value={formatCents(taxCents(sub, rate, small))} />}
        <div className="border-t border-(--color-line) pt-1">
          <Row label="Gesamt (brutto)" value={formatCents(grossCents(sub, rate, small))} bold />
        </div>
      </div>

      <label className="mt-4 block text-sm text-(--color-ink-muted)">
        Notiz (z. B. Gültigkeit)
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
          {d.status === 'accepted' && (
            <button onClick={() => createInvoice.mutate()} disabled={createInvoice.isPending}
              className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
              {createInvoice.isPending ? 'Erstellt …' : 'Rechnung erstellen'}
            </button>
          )}
          <button onClick={() => void pdfLaden()} disabled={pdfBusy}
            className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium disabled:opacity-40">
            {pdfBusy ? 'PDF wird erzeugt …' : 'PDF herunterladen'}
          </button>
          <button onClick={() => setEmailOpen((o) => !o)}
            className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium">
            Per E-Mail senden
          </button>
          {NEXT[d.status].map((t) => (
            <button key={t.to} onClick={() => status.mutate(t.to)} disabled={status.isPending}
              className="rounded border border-(--color-line) px-3 py-2 text-sm font-medium disabled:opacity-40">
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
          defaultSubject={defaultQuoteEmail(me?.orgName ?? '', d.number).subject}
          defaultBody={defaultQuoteEmail(me?.orgName ?? '', d.number).body}
          onSend={(input) => quotesApi.sendEmail(id, input)}
          onClose={() => setEmailOpen(false)} />
      )}
      {d.status === 'draft' && (
        <p className="mt-2 text-xs text-(--color-ink-muted)">
          Das PDF trägt im Entwurf sichtbar den Vermerk „ENTWURF" — erst nach „Als gesendet
          markieren" ist es ohne diesen Hinweis.
        </p>
      )}
      {status.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-warn)">
          {status.error instanceof ApiError ? status.error.message : 'Statuswechsel fehlgeschlagen.'}
        </p>
      )}
      {createInvoice.isError && (
        <p role="alert" className="mt-2 text-sm text-(--color-warn)">
          {createInvoice.error instanceof ApiError ? createInvoice.error.message : 'Rechnung nicht erstellt.'}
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
