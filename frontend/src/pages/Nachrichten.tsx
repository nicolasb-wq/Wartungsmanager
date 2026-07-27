// ADR-0052 (④b) — Techniker-Sicht: eigener Nachrichten-Verlauf mit dem Büro. Laden
// quittiert die Büro-Nachrichten als gelesen; der Techniker kann antworten.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { techniciansApi } from '../api'
import { ListSkeleton, LoadError } from '../components/ListStates'

const fmtMsg = (iso: string) =>
  new Date(iso).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })

export default function Nachrichten() {
  const qc = useQueryClient()
  const [text, setText] = useState('')

  const thread = useQuery({ queryKey: ['me', 'messages'], queryFn: () => techniciansApi.myThread() })
  const reply = useMutation({
    mutationFn: () => techniciansApi.reply(text.trim()),
    onSuccess: () => {
      setText('')
      void qc.invalidateQueries({ queryKey: ['me', 'messages'] })
      void qc.invalidateQueries({ queryKey: ['me', 'messages', 'unread'] })
    },
  })

  return (
    <section className="mx-auto flex max-w-xl flex-col" style={{ minHeight: '60vh' }}>
      <h1 className="text-xl font-semibold">Nachrichten</h1>
      <p className="mt-1 text-sm text-(--color-ink-muted)">Nachrichten von Ihrem Büro.</p>

      <div className="mt-4 flex-1">
        {thread.isPending && <ListSkeleton rows={4} label="Nachrichten werden geladen …" />}
        {thread.isError && (
          <LoadError message="Nachrichten konnten nicht geladen werden." onRetry={() => void thread.refetch()} />
        )}
        {thread.isSuccess && thread.data.length === 0 && (
          <p className="text-sm text-(--color-ink-muted)">Noch keine Nachrichten.</p>
        )}
        {thread.isSuccess && thread.data.length > 0 && (
          <ul className="space-y-2">
            {thread.data.map((m) => (
              <li key={m.id} className={m.fromTechnician ? 'text-right' : 'text-left'}>
                <div className={`inline-block max-w-[85%] rounded-lg px-3 py-1.5 text-sm ${
                  m.fromTechnician
                    ? 'bg-(--color-accent) text-(--color-accent-ink)'
                    : 'bg-(--color-surface-raised) border border-(--color-line)'}`}>
                  {m.body}
                  {m.relatedTaskLabel && (
                    <span className="mt-1 block text-xs opacity-80">↪ {m.relatedTaskLabel}</span>
                  )}
                  <span className="mt-0.5 block text-xs opacity-70">{m.senderName} · {fmtMsg(m.createdAt)}</span>
                </div>
              </li>
            ))}
          </ul>
        )}
      </div>

      {reply.isError && (
        <p role="alert" className="mt-4 text-sm text-(--color-warn)">
          Antwort konnte nicht gesendet werden. Bitte erneut versuchen.
        </p>
      )}
      <form onSubmit={(e) => { e.preventDefault(); if (text.trim()) reply.mutate() }}
        className={`flex gap-2 ${reply.isError ? 'mt-2' : 'mt-4'}`}>
        <input value={text} onChange={(e) => setText(e.target.value)}
          placeholder="Antwort an das Büro …" aria-label="Antwort"
          className="min-w-0 flex-1 rounded border border-(--color-line) bg-(--color-surface-raised) px-3 py-2 text-sm" />
        <button type="submit" disabled={!text.trim() || reply.isPending}
          className="rounded bg-(--color-accent) px-4 py-2 text-sm font-medium text-(--color-accent-ink) disabled:opacity-50">
          Senden
        </button>
      </form>
    </section>
  )
}
