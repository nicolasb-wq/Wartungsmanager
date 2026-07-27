// A2 (ADR-0069): Panel zum Versenden eines Belegs (Angebot/Rechnung) als PDF per E-Mail.
// Empfänger/Betreff/Nachricht sind vorbelegt und vor dem Senden bearbeitbar. Der eigentliche
// Versand (inkl. Testmodus-Umleitung an die Betriebsadresse) passiert im Backend.
import { useMutation } from '@tanstack/react-query'
import { useState } from 'react'
import { ApiError } from '../api/http/client'
import type { SendDocumentEmailInput, SendDocumentEmailResult } from '../api/types'

export default function SendDocumentDialog({
  defaultTo, defaultSubject, defaultBody, onSend, onClose,
}: {
  defaultTo: string
  defaultSubject: string
  defaultBody: string
  onSend: (input: SendDocumentEmailInput) => Promise<SendDocumentEmailResult>
  onClose: () => void
}) {
  const [to, setTo] = useState(defaultTo)
  const [subject, setSubject] = useState(defaultSubject)
  const [body, setBody] = useState(defaultBody)

  const send = useMutation({
    mutationFn: () => onSend({ to: to.trim() || null, subject, body }),
  })

  // Punkt in der Domain verlangen: „a@b" ist keine zustellbare Adresse.
  const emailUngueltig = !!to.trim() && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(to.trim())
  const kannSenden = !emailUngueltig && subject.trim().length > 0 && body.trim().length > 0

  if (send.isSuccess) {
    return (
      <div className="mt-2 rounded-lg border border-(--color-ok) bg-(--color-surface-raised) p-3 text-sm">
        <p role="status" className="font-medium text-(--color-ok)">E-Mail versendet ✓</p>
        <p className="mt-1 text-(--color-ink-muted)">
          {send.data.testMode
            ? `Testmodus aktiv — gesendet an die Betriebsadresse (${send.data.sentTo}) statt an die Kundschaft.`
            : `Gesendet an ${send.data.sentTo}.`}
        </p>
        <button onClick={onClose} className="mt-2 text-(--color-ink-muted) hover:underline">Schließen</button>
      </div>
    )
  }

  return (
    <div className="mt-2 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3">
      <div className="flex items-center justify-between gap-2">
        <p className="text-sm font-medium">Per E-Mail senden</p>
        <button onClick={onClose} className="text-sm text-(--color-ink-muted) hover:underline">Schließen</button>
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
          value={body} onChange={(e) => setBody(e.target.value)} rows={7}
          className="mt-1 w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2 text-sm" />
      </label>

      <p className="mt-1 text-xs text-(--color-ink-muted)">
        Der Beleg wird als PDF angehängt. Im Testmodus geht die Mail an die Betriebsadresse statt an die Kundschaft.
      </p>

      <div className="mt-3 flex items-center gap-3">
        <button
          disabled={!kannSenden || send.isPending}
          onClick={() => send.mutate()}
          className="rounded bg-(--color-accent) px-3 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-40">
          {send.isPending ? 'Sendet …' : 'Senden'}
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
