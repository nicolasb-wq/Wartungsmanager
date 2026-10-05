// ADR-0051 (④a) — Büro-Seite „Techniker": je aktivem Techniker Auslastung (relativ zum
// meistausgelasteten), zugeordnete Kunden und vergangene/kommende Termine. Reine Lese-
// Ansicht; die Zählregeln + der Org-Scope liegen im Backend (office-only Endpoint).
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { techniciansApi } from '../api'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { statusLabel, type TaskStatus } from '../lib/ampel'
import { useUrlZustand, urlText } from '../lib/urlZustand'
import type { TechnicianAppointment, TechnicianOverview } from '../api/types'

const fmtTermin = (iso: string) =>
  new Date(iso).toLocaleDateString('de-DE', {
    weekday: 'short', day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit',
  })

const fmtMsg = (iso: string) =>
  new Date(iso).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })

export default function Techniker() {
  const q = useQuery({ queryKey: ['technicians', 'overview'], queryFn: () => techniciansApi.overview() })

  return (
    <section className="mx-auto max-w-3xl">
      <h1 className="text-xl font-semibold">Techniker</h1>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Auslastung, zugeordnete Kunden und Termine je Techniker.
      </p>

      {q.isPending && <div className="mt-4"><ListSkeleton rows={3} label="Techniker-Übersicht wird geladen …" /></div>}
      {q.isError && (
        <div className="mt-4">
          <LoadError message="Übersicht konnte nicht geladen werden." onRetry={() => void q.refetch()} />
        </div>
      )}
      {q.isSuccess && q.data.length === 0 && (
        <p className="mt-4 text-sm text-(--color-ink-muted)">
          Noch keine aktiven Techniker angelegt (unter „Einstellungen → Benutzer").
        </p>
      )}
      {q.isSuccess && q.data.length > 0 && (
        <div className="mt-4 space-y-4">
          {q.data.map((t) => <TechCard key={t.id} t={t} />)}
        </div>
      )}
    </section>
  )
}

/** WM-02: Welcher Nachrichtenverlauf offen ist, steht in der URL — das Buero
 *  kann damit „der Verlauf mit Meyer" verlinken. Der Nachrichtentext selbst
 *  bleibt lokal: ein unversandter Entwurf gehoert nicht in eine teilbare Adresse,
 *  und `.claude/rules/ui-design.md` verlangt, Entwuerfe beim Mandantenwechsel zu
 *  verwerfen — die URL ueberlebt den aber. */
const CHAT_CODEC = urlText('')

function TechCard({ t }: { t: TechnicianOverview }) {
  // C2 (ADR-0057): Auslastung „diese Woche" gegen die Soll-Kapazität (Termine/Woche).
  // Ohne gesetzte Kapazität (0/null) ist die Auslastung nicht definiert — sonst
  // ergäbe die Division Infinity/NaN und die Anzeige „Infinity%".
  const hasCapacity = t.capacityPerWeek > 0
  const pct = hasCapacity ? Math.round((t.next7Count / t.capacityPerWeek) * 100) : 0
  const over = pct > 100
  const [chatFuer, setChatFuer] = useUrlZustand('chat', CHAT_CODEC, 'anfuegen')
  const showChat = chatFuer === t.id
  // 'anfuegen' im Verlauf: „Zurueck" schliesst den Verlauf wieder — auf dem Handy
  // die erwartete Geste. Beim Oeffnen wird ein etwaiger anderer Verlauf ersetzt,
  // es ist also immer hoechstens einer offen (wie vorher auch, nur jetzt sichtbar).
  return (
    <article className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-4">
      <header className="flex items-baseline justify-between gap-3">
        <h2 className="font-semibold">
          {t.name}
          {t.unreadCount > 0 && (
            <span className="ml-2 rounded-full bg-(--color-warn) px-2 py-0.5 text-xs font-medium text-(--color-accent-ink)"
              aria-label={`${t.unreadCount} neue Nachrichten`}>
              {t.unreadCount} neu
            </span>
          )}
        </h2>
        <span className="text-xs text-(--color-ink-muted)">
          {t.upcomingCount} kommend · {t.next7Count}/{hasCapacity ? t.capacityPerWeek : '—'} diese Woche · {t.openCount} offen
        </span>
      </header>

      {/* Auslastungsanzeige — echte Soll-Kapazität (Termine/Woche, C2/ADR-0057):
          geplante Termine der nächsten 7 Tage gegen die Kapazität. Über 100 % = überbucht.
          Ohne hinterlegte Kapazität wird statt einer irreführenden Prozentzahl ein Hinweis gezeigt. */}
      {hasCapacity ? (
        <div className="mt-2"
          aria-label={`Auslastung ${pct} Prozent (${t.next7Count} von ${t.capacityPerWeek} diese Woche)`}>
          <div className="flex items-center justify-between text-xs text-(--color-ink-muted)">
            <span>Auslastung diese Woche</span>
            <span className={over ? 'font-medium text-(--color-warn)' : ''}>
              {pct}%{over ? ' — über Kapazität' : ''}
            </span>
          </div>
          <div className="mt-1 h-2 w-full overflow-hidden rounded-full bg-(--color-surface)">
            <div className={`h-full rounded-full ${over ? 'bg-(--color-warn)' : 'bg-(--color-accent)'}`}
              style={{ width: `${Math.min(100, pct)}%` }} />
          </div>
        </div>
      ) : (
        <p className="mt-2 text-xs text-(--color-ink-muted)">
          Keine Wochenkapazität hinterlegt — Auslastung nicht berechenbar.
        </p>
      )}

      {t.customers.length > 0 && (
        <div className="mt-3 flex flex-wrap gap-1.5">
          {t.customers.map((c) => (
            <span key={c} className="rounded-full border border-(--color-line) px-2 py-0.5 text-xs text-(--color-ink-muted)">
              {c}
            </span>
          ))}
        </div>
      )}

      <div className="mt-3 grid gap-4 sm:grid-cols-2">
        <ApptList title="Kommende Termine" items={t.upcoming} empty="Keine kommenden Termine." />
        <ApptList title="Zuletzt erledigt" items={t.recentPast} empty="Noch keine Termine." />
      </div>

      <button
        onClick={() => setChatFuer(showChat ? '' : t.id)}
        aria-expanded={showChat}
        className="mt-3 rounded border border-(--color-line) px-3 py-1.5 text-xs font-medium">
        {showChat ? 'Nachrichten schließen' : 'Nachricht senden / Verlauf'}
      </button>
      {showChat && <TechThread technicianId={t.id} upcoming={t.upcoming} />}
    </article>
  )
}

// ADR-0052 (④b): Büro-seitiger Verlauf mit einem Techniker — laden quittiert dessen
// Nachrichten als gelesen; senden optional an einen kommenden Termin gekoppelt.
function TechThread({ technicianId, upcoming }: { technicianId: string; upcoming: TechnicianAppointment[] }) {
  const qc = useQueryClient()
  const [text, setText] = useState('')
  const [taskId, setTaskId] = useState('')

  const thread = useQuery({
    queryKey: ['technicians', 'thread', technicianId],
    queryFn: () => techniciansApi.thread(technicianId),
  })
  const send = useMutation({
    mutationFn: () => techniciansApi.send(technicianId, text.trim(), taskId || undefined),
    onSuccess: () => {
      setText(''); setTaskId('')
      void qc.invalidateQueries({ queryKey: ['technicians', 'thread', technicianId] })
      void qc.invalidateQueries({ queryKey: ['technicians', 'overview'] })
    },
  })

  return (
    <div className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface) p-3">
      {thread.isPending && <p className="text-sm text-(--color-ink-muted)">Verlauf lädt …</p>}
      {thread.isError && (
        <div className="mb-3">
          <LoadError message="Verlauf konnte nicht geladen werden." onRetry={() => void thread.refetch()} />
        </div>
      )}
      {thread.isSuccess && thread.data.length === 0 && (
        <p className="text-sm text-(--color-ink-muted)">Noch keine Nachrichten.</p>
      )}
      {thread.isSuccess && thread.data.length > 0 && (
        <ul className="mb-3 space-y-2">
          {thread.data.map((m) => (
            <li key={m.id} className={m.fromTechnician ? 'text-left' : 'text-right'}>
              <div className={`inline-block max-w-[85%] rounded-lg px-3 py-1.5 text-sm ${
                m.fromTechnician
                  ? 'bg-(--color-surface-raised) border border-(--color-line)'
                  : 'bg-(--color-accent) text-(--color-accent-ink)'}`}>
                {m.body}
                {m.relatedTaskLabel && (
                  <span className="mt-1 block text-xs opacity-80">↪ {m.relatedTaskLabel}</span>
                )}
                <span className="mt-0.5 block text-xs opacity-70">
                  {m.senderName} · {fmtMsg(m.createdAt)}
                </span>
              </div>
            </li>
          ))}
        </ul>
      )}

      <form onSubmit={(e) => { e.preventDefault(); if (text.trim()) send.mutate() }} className="space-y-2">
        {upcoming.length > 0 && (
          <select value={taskId} onChange={(e) => setTaskId(e.target.value)}
            aria-label="Optionaler Termin-Bezug"
            className="w-full rounded border border-(--color-line) bg-(--color-surface-raised) px-2 py-1.5 text-sm">
            <option value="">Ohne Termin-Bezug</option>
            {upcoming.map((a) => (
              <option key={a.taskId} value={a.taskId}>{a.customerName} — {a.assetLabel}</option>
            ))}
          </select>
        )}
        <div className="flex gap-2">
          <input value={text} onChange={(e) => setText(e.target.value)}
            placeholder="Nachricht an den Techniker …" aria-label="Nachricht"
            className="min-w-0 flex-1 rounded border border-(--color-line) bg-(--color-surface-raised) px-3 py-1.5 text-sm" />
          <button type="submit" disabled={!text.trim() || send.isPending}
            className="rounded bg-(--color-accent) px-3 py-1.5 text-sm font-medium text-(--color-accent-ink) disabled:opacity-50">
            Senden
          </button>
        </div>
      </form>
    </div>
  )
}

function ApptList({ title, items, empty }: { title: string; items: TechnicianAppointment[]; empty: string }) {
  return (
    <div>
      <h3 className="mb-1 text-xs font-medium tracking-wide text-(--color-ink-muted) uppercase">{title}</h3>
      {items.length === 0 ? (
        <p className="text-sm text-(--color-ink-muted)">{empty}</p>
      ) : (
        <ul className="space-y-1">
          {items.map((a) => (
            <li key={a.taskId} className="text-sm">
              <span className="font-medium">{a.customerName}</span>
              <span className="text-(--color-ink-muted)"> — {a.assetLabel}</span>
              <span className="block text-xs text-(--color-ink-muted)">
                {fmtTermin(a.start)} Uhr · {a.city} · {statusLabel[a.status as TaskStatus] ?? a.status}
              </span>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
