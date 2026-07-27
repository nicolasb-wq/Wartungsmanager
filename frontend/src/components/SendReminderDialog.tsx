// Mahnwesen (ADR-0070): Panel zum Versenden einer Mahnung. Zeigt die Betrags-Aufstellung
// (Rechnungsbetrag + Mahngebühr = Gesamtforderung) der NÄCHSTEN Mahnstufe und lässt
// Empfänger/Betreff/Text vor dem Senden bearbeiten. Der Versand (Testmodus-Umleitung,
// Rechnungs-PDF im Anhang, Fortführen des Mahnstands) passiert im Backend.
import { useMutation } from '@tanstack/react-query'
import { useState } from 'react'
import { ApiError } from '../api/http/client'
import { formatCents } from '../lib/money'
import type { ReminderResult, SendDocumentEmailInput } from '../api/types'

export default function SendReminderDialog({
  stageLabel, grossCents, feeCents, totalCents,
  defaultTo, defaultSubject, defaultBody, onSend, onClose, onSent,
}: {
  stageLabel: string
  grossCents: number
  feeCents: number
  totalCents: number
  defaultTo: string
  defaultSubject: string
  defaultBody: string
  onSend: (input: SendDocumentEmailInput) => Promise<ReminderResult>
  onClose: () => void
  onSent?: () => void
}) {
  const [to, setTo] = useState(defaultTo)
  const [subject, setSubject] = useState(defaultSubject)
  const [body, setBody] = useState(defaultBody)

  const send = useMutation({
    mutationFn: () => onSend({ to: to.trim() || null, subject, body }),
    onSuccess: () => onSent?.(),
  })

  // Punkt in der Domain verlangen: „a@b" ist keine zustellbare Adresse.
  const emailUngueltig = !!to.trim() && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(to.trim())
  const kannSenden = !emailUngueltig && subject.trim().length > 0 && body.trim().length > 0

  if (send.isSuccess) {
    return (
      <div className="mt-2 rounded-lg border border-(--color-ok) bg-(--color-surface-raised) p-3 text-sm">
        <p role="status" className="font-medium text-(--color-ok)">{send.data.stageLabel} versendet ✓</p>
        <p className="mt-1 text-(--color-ink-muted)">
          {send.data.testMode
            ? `Testmodus aktiv — gesendet an die Betriebsadresse (${send.data.sentTo}) statt an die Kundschaft.`
            : `Gesendet an ${send.data.sentTo}.`}
          {send.data.feeCents > 0 && ` Mahngebühr ${formatCents(send.data.feeCents)} berechnet.`}
        </p>
        <button onClick={onClose} className="mt-2 text-(--color-ink-muted) hover:underline">Schließen</button>
      </div>
    )
  }

  return (
    <div className="mt-2 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3"
         data-testid="mahnung-dialog">
      <div className="flex items-center justify-between gap-2">
        <p className="text-sm font-medium">{stageLabel} senden</p>
        <button onClick={onClose} className="text-sm text-(--color-ink-muted) hover:underline">Schließen</button>
      </div>

      {/* Betrags-Aufstellung der nächsten Stufe */}
      <div className="mt-2 rounded border border-(--color-line) bg-(--color-surface) p-2 text-sm">
        <div className="flex justify-between text-(--color-ink-muted)">
          <span>Rechnungsbetrag</span><span className="tabular-nums">{formatCents(grossCents)}</span>
        </div>
        <div className="flex justify-between text-(--color-ink-muted)">
          <span>Mahngebühr</span><span className="tabular-nums">{feeCents > 0 ? formatCents(feeCents) : '—'}</span>
        </div>
        <div className="mt-1 flex justify-between border-t border-(--color-line) pt-1 font-semibold">
          <span>Gesamtforderung</span>
          <span className="tabular-nums" data-testid="mahnung-gesamt">{formatCents(totalCents)}</span>
        </div>
      </div>

      <label className="mt-2 block text-sm text-(--color-ink-muted)">
        Empfänger
        <input
          value={to} onChange={(e) => setTo(e.target.value)} type="email"
          placeholder="kunde@example.de"
          aria-invalid={emailUngueltig}
          className={`mt-1 w-full rounded border px-3 py-2 text-sm bg-(--color-surface) ${
            emailUngueltig ? 'border-(--color-overdue)' : 'border-(--color-line)'}`} />
      </label>

      <label className="mt-2 block text-sm text-(--color-ink-muted)">
        Betreff
        <input
          value={subject} onChange={(e) => setSubject(e.target.value)}
          className="mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
      </label>

      <label className="mt-2 block text-sm text-(--color-ink-muted)">
        Nachricht
        <textarea
          value={body} onChange={(e) => setBody(e.target.value)} rows={9}
          className="mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
      </label>

      <p className="mt-1 text-xs text-(--color-ink-muted)">
        Die Rechnung wird als PDF angehängt. Im Testmodus geht die Mail an die Betriebsadresse statt an die Kundschaft.
      </p>

      <div className="mt-3 flex items-center gap-3">
        <button
          disabled={!kannSenden || send.isPending}
          onClick={() => send.mutate()}
          data-testid="mahnung-senden"
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          {send.isPending ? 'Sendet …' : `${stageLabel} senden`}
        </button>
        {emailUngueltig && <span className="text-sm text-(--color-warn)">Bitte eine gültige E-Mail angeben.</span>}
        {send.isError && (
          <span role="alert" className="text-sm text-(--color-overdue)">
            {send.error instanceof ApiError ? send.error.message : 'Senden fehlgeschlagen.'}
          </span>
        )}
      </div>
    </div>
  )
}
