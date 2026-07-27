// Zahlungen (ADR-0071): Zahlungseingänge einer Rechnung — Forderung/bezahlt/offen, Liste der
// Zahlungen (mit Entfernen) und ein Formular zum Erfassen (Teil- oder Vollzahlung). Volle Deckung
// setzt die Rechnung automatisch auf „bezahlt" (Backend). Nur bei gestellter/bezahlter Rechnung.
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { invoicesApi } from '../api'
import { ApiError } from '../api/http/client'
import { formatCents, parseEuroToCents } from '../lib/money'
import { localDay } from '../lib/plan'
import type { InvoiceDetail } from '../api/types'

function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleDateString('de-DE') : '—'
}

export default function ZahlungenSektion({ d }: { d: InvoiceDetail }) {
  const qc = useQueryClient()
  const invalidate = () => {
    qc.invalidateQueries({ queryKey: ['invoice', d.id] })
    qc.invalidateQueries({ queryKey: ['invoices'] })
  }
  const heute = localDay(new Date())   // FE-2: lokaler Tag, nicht UTC (Vorbelegung Zahldatum)
  const forderung = d.grossCents + d.reminderFeeCents

  const [betrag, setBetrag] = useState('')
  const [datum, setDatum] = useState(heute)
  const [notiz, setNotiz] = useState('')

  const add = useMutation({
    mutationFn: () => invoicesApi.addPayment(d.id, {
      amountCents: parseEuroToCents(betrag) ?? 0, paidOn: datum, note: notiz.trim() || null,
    }),
    onSuccess: () => { setBetrag(''); setNotiz(''); invalidate() },
  })
  const remove = useMutation({
    mutationFn: (paymentId: string) => invoicesApi.deletePayment(d.id, paymentId),
    onSuccess: invalidate,
  })

  const betragCents = parseEuroToCents(betrag)
  const betragUngueltig = betrag.trim() !== '' && (betragCents === null || betragCents <= 0)
  const kannBuchen = betragCents !== null && betragCents > 0 && !add.isPending

  return (
    <div className="mt-6 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4"
         data-testid="zahlungen-sektion">
      <h2 className="font-semibold">Zahlungen</h2>

      <div className="mt-2 grid grid-cols-3 gap-x-6 gap-y-1 text-sm">
        <Betrag label="Forderung" value={formatCents(forderung)} />
        <Betrag label="Bezahlt" value={formatCents(d.paidCents)} tone="ok" />
        <Betrag label="Offen" value={formatCents(d.openCents)} tone={d.openCents > 0 ? 'over' : 'ok'}
          testid="zahlungen-offen" />
      </div>

      {/* Liste bisheriger Zahlungen */}
      {d.payments.length > 0 && (
        <ul className="mt-3 divide-y divide-(--color-line) text-sm">
          {d.payments.map((p) => (
            <li key={p.id} className="flex items-center justify-between gap-3 py-1.5">
              <span className="tabular-nums">
                {formatDate(p.paidOn)} · <span className="font-medium">{formatCents(p.amountCents)}</span>
                {p.note && <span className="text-(--color-ink-muted)"> · {p.note}</span>}
              </span>
              <button
                onClick={() => { if (window.confirm('Diese Zahlung wirklich entfernen?')) remove.mutate(p.id) }}
                disabled={remove.isPending}
                className="text-xs text-(--color-overdue) hover:underline disabled:opacity-40">Entfernen</button>
            </li>
          ))}
        </ul>
      )}

      {/* Erfassen — nur solange etwas offen ist */}
      {d.openCents > 0 ? (
        <div className="mt-3 flex flex-wrap items-end gap-2">
          <label className="text-sm text-(--color-ink-muted)">
            Betrag (€)
            <input inputMode="decimal" value={betrag} onChange={(e) => setBetrag(e.target.value)}
              placeholder={(d.openCents / 100).toFixed(2).replace('.', ',')}
              aria-label="Zahlungsbetrag in Euro" data-testid="zahlung-betrag"
              className={`mt-1 block w-28 rounded border px-3 py-2 text-sm bg-(--color-surface) ${
                betragUngueltig ? 'border-(--color-overdue)' : 'border-(--color-line)'}`} />
          </label>
          <label className="text-sm text-(--color-ink-muted)">
            Datum
            <input type="date" value={datum} onChange={(e) => setDatum(e.target.value)}
              aria-label="Zahlungsdatum"
              className="mt-1 block rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
          </label>
          <label className="min-w-40 flex-1 text-sm text-(--color-ink-muted)">
            Notiz (optional)
            <input value={notiz} onChange={(e) => setNotiz(e.target.value)}
              placeholder="z. B. Überweisung"
              className="mt-1 block w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
          </label>
          <button
            onClick={() => setBetrag((d.openCents / 100).toFixed(2).replace('.', ','))}
            className="rounded border border-(--color-line) px-3 py-2 text-sm">Offenen Betrag</button>
          <button
            disabled={!kannBuchen} onClick={() => add.mutate()} data-testid="zahlung-buchen"
            className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
            {add.isPending ? 'Bucht …' : 'Zahlung buchen'}
          </button>
        </div>
      ) : (
        <p className="mt-3 text-sm text-(--color-ok)">Vollständig bezahlt ✓</p>
      )}

      {betragUngueltig && <p className="mt-1 text-sm text-(--color-warn)">Bitte einen gültigen Betrag &gt; 0 angeben.</p>}
      {add.isError && (
        <p role="alert" className="mt-1 text-sm text-(--color-overdue)">
          {add.error instanceof ApiError ? add.error.message : 'Buchen fehlgeschlagen.'}
        </p>
      )}
      {/* Zweitprüfung Etappe 1 (Z-16): Nur der Buchungsfehler wurde angezeigt. Scheiterte das
          ENTFERNEN einer Zahlung — realistisch mit 409 aus dem Freeze-Trigger, wenn die Rechnung
          nicht mehr änderbar ist —, verschwand die Meldung ersatzlos: die Zahlung blieb in der
          Liste stehen, ohne Erklärung. Bei Geldbuchungen ist genau das die Stelle, an der man dem
          Bildschirm glauben können muss. */}
      {remove.isError && (
        <p role="alert" className="mt-1 text-sm text-(--color-overdue)">
          {remove.error instanceof ApiError ? remove.error.message : 'Die Zahlung konnte nicht entfernt werden.'}
        </p>
      )}
    </div>
  )
}

function Betrag({ label, value, tone, testid }: {
  label: string; value: string; tone?: 'ok' | 'over'; testid?: string
}) {
  const cls = tone === 'over' ? 'text-(--color-overdue)' : tone === 'ok' ? 'text-(--color-ok)' : ''
  return (
    <div>
      <span className="block text-xs text-(--color-ink-muted)">{label}</span>
      <span className={`block font-semibold tabular-nums ${cls}`} data-testid={testid}>{value}</span>
    </div>
  )
}
