// ADR-0049 — Öffentliche, LOGIN-LOSE Verschiebe-Seite. Der Kunde öffnet den
// signierten Link aus der Erinnerungs-Mail (Route /termin/:token, außerhalb des
// Auth-Gates in main.tsx) und trägt einen Wunschtermin ein. Der Wunsch ist ein
// REQUEST: das Büro bestätigt ihn später mit den Terminierungs-Werkzeugen.
// Die gesamte Sicherheit trägt der Token — diese Seite kennt keine Sitzung.
import { useMutation, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { rescheduleApi } from '../api'
import type { RescheduleView } from '../api/types'

const fmt = (iso: string) =>
  new Date(iso + 'T00:00:00').toLocaleDateString('de-DE', {
    weekday: 'long', day: '2-digit', month: 'long', year: 'numeric',
  })

export default function TerminVerschieben() {
  const { token = '' } = useParams()
  const view = useQuery({
    queryKey: ['reschedule', token],
    queryFn: () => rescheduleApi.get(token),
    retry: false,
  })

  return (
    <div className="min-h-dvh bg-(--color-surface) px-4 py-10 text-(--color-ink)">
      <main className="mx-auto max-w-md">
        <header className="mb-6 flex items-center gap-2">
          <span className="plakette text-(--color-accent)" aria-hidden="true">WM</span>
          <span className="font-semibold">Terminverschiebung</span>
        </header>

        {view.isPending && (
          <p role="status" className="text-(--color-ink-muted)">Termin wird geladen …</p>
        )}
        {view.isError && (
          <div role="alert" className="rounded-lg border border-(--color-warn) bg-(--color-surface-raised) p-4">
            <p className="font-semibold">Dieser Link ist leider ungültig oder abgelaufen.</p>
            <p className="mt-1 text-sm text-(--color-ink-muted)">
              Bitte wenden Sie sich direkt an Ihren Wartungsbetrieb, um einen neuen Termin zu vereinbaren.
            </p>
          </div>
        )}
        {view.isSuccess && <Formular token={token} view={view.data} />}
        {view.isSuccess && <Rechtliches view={view.data} />}
      </main>
    </div>
  )
}

// A3 (ADR-0068): Impressum + Datenschutz des Betriebs — auf einer öffentlichen
// Kundenseite gehören sie rechtlich hin. Nur anzeigen, was der Betrieb gepflegt hat;
// als aufklappbarer Fuß, damit die Terminwahl im Vordergrund bleibt.
function Rechtliches({ view }: { view: RescheduleView }) {
  const texte = [
    { label: 'Impressum', text: view.impressum },
    { label: 'Datenschutz', text: view.datenschutz },
  ].filter((t) => !!t.text?.trim())
  if (texte.length === 0) return null

  return (
    <footer className="mt-4 text-sm">
      {texte.map((t) => (
        <details key={t.label} className="border-t border-(--color-line) py-2">
          <summary className="cursor-pointer text-(--color-ink-muted)">{t.label}</summary>
          <p className="mt-2 whitespace-pre-wrap text-(--color-ink-muted)">{t.text}</p>
        </details>
      ))}
    </footer>
  )
}

function Formular({ token, view }: { token: string; view: RescheduleView }) {
  const [date, setDate] = useState<string>(view.alreadyRequestedDate ?? '')
  const submit = useMutation({
    mutationFn: (isoDate: string) => rescheduleApi.submit(token, isoDate),
  })

  const done = submit.isSuccess
  const chosen = submit.data?.requestedDate ?? view.alreadyRequestedDate

  return (
    <section className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-5">
      <h1 className="text-lg font-semibold">{view.orgName}</h1>
      <dl className="mt-3 space-y-1 text-sm">
        <div className="flex justify-between gap-3">
          <dt className="text-(--color-ink-muted)">Anlage</dt><dd className="font-medium">{view.assetLabel}</dd>
        </div>
        <div className="flex justify-between gap-3">
          <dt className="text-(--color-ink-muted)">Kunde</dt><dd className="font-medium">{view.customerName}</dd>
        </div>
        <div className="flex justify-between gap-3">
          <dt className="text-(--color-ink-muted)">Möglicher Zeitraum</dt>
          <dd className="text-right">{fmt(view.minDate)} –<br />{fmt(view.maxDate)}</dd>
        </div>
      </dl>

      {done && chosen ? (
        <div role="status" className="mt-5 rounded-lg border border-(--color-accent) bg-(--color-surface) p-4">
          <p className="font-semibold">Vielen Dank! Ihr Wunschtermin ist eingegangen.</p>
          <p className="mt-1 text-sm text-(--color-ink-muted)">
            Gewünscht: <span className="font-medium text-(--color-ink)">{fmt(chosen)}</span>.
            Ihr Betrieb bestätigt den Termin und meldet sich bei Ihnen. Sie können dieses Fenster schließen.
          </p>
        </div>
      ) : (
        <form
          className="mt-5 space-y-4"
          onSubmit={(e) => { e.preventDefault(); if (date) submit.mutate(date) }}
        >
          {view.alreadyRequestedDate && (
            <p className="rounded-lg border border-(--color-line) bg-(--color-surface) p-3 text-sm text-(--color-ink-muted)">
              Sie haben bereits den {fmt(view.alreadyRequestedDate)} gewünscht. Sie können ihn hier ändern.
            </p>
          )}

          {view.suggestions.length > 0 ? (
            <fieldset>
              {/* ADR-0050 (③): Vorschläge = Tage, an denen ohnehin ein Techniker in der
                  PLZ-Region unterwegs ist — spart Anfahrt, oft der schnellere Termin. */}
              <legend className="mb-2 text-sm font-medium">Wir sind ohnehin in Ihrer Nähe am …</legend>
              <div className="flex flex-wrap gap-2">
                {view.suggestions.map((s) => (
                  <button
                    key={s}
                    type="button"
                    aria-pressed={date === s}
                    onClick={() => setDate(s)}
                    className={`rounded-full border px-3 py-1.5 text-sm ${
                      date === s
                        ? 'border-(--color-accent) bg-(--color-accent) text-(--color-accent-ink)'
                        : 'border-(--color-line) hover:border-(--color-accent)'
                    }`}
                  >
                    {new Date(s + 'T00:00:00').toLocaleDateString('de-DE',
                      { weekday: 'short', day: '2-digit', month: '2-digit' })}
                  </button>
                ))}
              </div>
            </fieldset>
          ) : (
            <p className="rounded-lg border border-(--color-line) bg-(--color-surface) p-3 text-sm text-(--color-ink-muted)">
              Aktuell ist keine Tour in Ihrer Nähe geplant. Wählen Sie einfach ein Datum —
              Ihr Betrieb stimmt sich dann mit Ihnen ab.
            </p>
          )}

          <div>
            <label htmlFor="wunschdatum" className="mb-1 block text-sm font-medium">
              {view.suggestions.length > 0 ? 'Oder ein anderes Datum wählen' : 'Wunschdatum wählen'}
            </label>
            <input
              id="wunschdatum"
              type="date"
              value={date}
              min={view.minDate}
              max={view.maxDate}
              onChange={(e) => setDate(e.target.value)}
              className="w-full rounded border border-(--color-line) bg-(--color-surface) px-3 py-2"
            />
          </div>

          {submit.isError && (
            <p role="alert" className="text-sm text-(--color-warn)">
              {submit.error instanceof Error ? submit.error.message : 'Dieses Datum ist nicht möglich.'}
            </p>
          )}

          <button
            type="submit"
            disabled={!date || submit.isPending}
            className="w-full rounded bg-(--color-accent) px-4 py-2.5 font-medium text-(--color-accent-ink) disabled:opacity-50"
          >
            {submit.isPending ? 'Wird gesendet …' : 'Wunschtermin senden'}
          </button>
        </form>
      )}
    </section>
  )
}
