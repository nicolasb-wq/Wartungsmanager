// C4 (ADR-0059) — Einsatzplan „wer hat wann was" (Büro-Dispo). Raster Techniker × Tage,
// umschaltbar Woche/Tag, mit „Nicht zugewiesen"-Zeile. Reine Sicht auf vorhandene Daten
// (tasksApi.list + technicians), offline-fähig über den Read-Cache — kein neuer Endpunkt.
import { useQuery } from '@tanstack/react-query'
import { useMemo } from 'react'
import { cachedTaskList, cachedTechnicians } from '../api/offlineReads'
import { ListSkeleton, LoadError } from '../components/ListStates'
import { statusLabel } from '../lib/ampel'
import { addDays, buildBoard, dayKey, startOfWeekMonday, type DispatchAppt } from '../lib/dispatch'
import { useUrlZustand, urlAuswahl, urlTag } from '../lib/urlZustand'

type Mode = 'week' | 'day'

const today0 = () => { const n = new Date(); return new Date(n.getFullYear(), n.getMonth(), n.getDate()) }

/** WM-02: Ansicht und Anker-Tag stehen in der URL — eine Wochensicht ist damit
 *  teilbar („die Woche vom 12."). In der URL steht der Tag als `yyyy-mm-dd`
 *  (dieselbe Form, die `dayKey` erzeugt), im Code bleibt es ein Date. */
const MODUS_CODEC = urlAuswahl(['week', 'day'] as const, 'week')
/** `yyyy-mm-dd` → lokale Mitternacht. Bewusst feldweise statt `new Date(text)`:
 *  der String-Konstruktor liest ein reines Datum als UTC und wuerde den Tag
 *  westlich von Greenwich um eins zurueckdrehen. */
const tagZuDatum = (t: string) => {
  const [j, m, d] = t.split('-').map(Number)
  return new Date(j, m - 1, d)
}
const dayHeader = (d: Date) =>
  d.toLocaleDateString('de-DE', { weekday: 'short', day: '2-digit', month: '2-digit' })
const longDay = (d: Date) =>
  d.toLocaleDateString('de-DE', { weekday: 'long', day: '2-digit', month: '2-digit', year: 'numeric' })

export default function Einsatzplan() {
  const [mode, setMode] = useUrlZustand('ansicht', MODUS_CODEC)
  const tagCodec = useMemo(() => urlTag(() => dayKey(today0())), [])
  const [ankerTag, setAnkerTag] = useUrlZustand('tag', tagCodec)
  const anchor = useMemo(() => tagZuDatum(ankerTag), [ankerTag])

  const tasksQ = useQuery({ queryKey: ['tasks'], queryFn: cachedTaskList, networkMode: 'always' })
  const techsQ = useQuery({ queryKey: ['technicians'], queryFn: cachedTechnicians, networkMode: 'always' })

  const days = mode === 'week'
    ? Array.from({ length: 7 }, (_, i) => addDays(startOfWeekMonday(anchor), i))
    : [anchor]

  const board = tasksQ.data && techsQ.data ? buildBoard(tasksQ.data, techsQ.data, days) : []
  const shift = (n: number) => setAnkerTag(dayKey(addDays(anchor, mode === 'week' ? n * 7 : n)))
  const rangeLabel = mode === 'week'
    ? `${days[0].toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit' })}–${
        days[6].toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric' })}`
    : longDay(anchor)

  return (
    <section className="mx-auto max-w-5xl">
      <h1 className="text-xl font-semibold">Einsatzplan</h1>
      <p className="mt-1 text-sm text-(--color-ink-muted)">
        Wer hat wann was — terminierte Aufträge je Techniker.
      </p>

      <div className="mt-3 flex flex-wrap items-center gap-2">
        <div className="inline-flex overflow-hidden rounded border border-(--color-line)">
          {(['week', 'day'] as Mode[]).map((m) => (
            <button key={m} onClick={() => setMode(m)}
              aria-pressed={mode === m}
              className={`px-3 py-1.5 text-sm ${mode === m
                ? 'bg-(--color-accent) text-(--color-accent-ink)'
                : 'text-(--color-ink-muted)'}`}>
              {m === 'week' ? 'Woche' : 'Tag'}
            </button>
          ))}
        </div>
        <div className="ml-auto flex items-center gap-1">
          <button onClick={() => shift(-1)} aria-label="Zurück"
            className="rounded border border-(--color-line) px-2.5 py-1.5 text-sm">←</button>
          <button onClick={() => setAnkerTag(dayKey(today0()))}
            className="rounded border border-(--color-line) px-3 py-1.5 text-sm font-medium">Heute</button>
          <button onClick={() => shift(1)} aria-label="Weiter"
            className="rounded border border-(--color-line) px-2.5 py-1.5 text-sm">→</button>
        </div>
        <span className="w-full text-sm font-medium sm:w-auto">{rangeLabel}</span>
      </div>

      {(tasksQ.isPending || techsQ.isPending) && (
        <div className="mt-4"><ListSkeleton rows={6} label="Einsatzplan wird geladen …" /></div>
      )}
      {(tasksQ.isError || techsQ.isError) && (
        <div className="mt-4">
          <LoadError
            message="Einsatzplan konnte nicht geladen werden."
            onRetry={() => { void tasksQ.refetch(); void techsQ.refetch() }}
          />
        </div>
      )}

      {board.length > 0 && mode === 'week' && <WeekGrid board={board} days={days} />}
      {board.length > 0 && mode === 'day' && <DayList board={board} />}
      {board.length === 0 && !tasksQ.isPending && !techsQ.isPending
        && !tasksQ.isError && !techsQ.isError && (
        <p className="mt-4 text-sm text-(--color-ink-muted)">Keine aktiven Techniker.</p>
      )}
    </section>
  )
}

function ApptCard({ a }: { a: DispatchAppt }) {
  return (
    <div className="rounded border border-(--color-line) bg-(--color-surface) px-2 py-1 text-xs">
      <div className="font-medium">{a.timeLabel} · {a.customerName}</div>
      <div className="text-(--color-ink-muted)">{a.assetLabel}{a.city ? ` · ${a.city}` : ''}</div>
      <div className="text-(--color-ink-muted)">{statusLabel[a.status]}</div>
    </div>
  )
}

function WeekGrid({ board, days }: { board: ReturnType<typeof buildBoard>; days: Date[] }) {
  const todayKey = dayKey(today0())
  return (
    <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line)">
      <table className="w-full border-collapse text-sm">
        <thead>
          <tr className="bg-(--color-surface-raised)">
            <th className="sticky left-0 z-10 bg-(--color-surface-raised) p-2 text-left font-medium">Techniker</th>
            {days.map((d) => (
              <th key={dayKey(d)}
                className={`min-w-36 p-2 text-left font-medium ${
                  dayKey(d) === todayKey ? 'text-(--color-accent)' : 'text-(--color-ink-muted)'}`}>
                {dayHeader(d)}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {board.map((row) => (
            <tr key={row.id ?? '∅'} className="border-t border-(--color-line) align-top">
              <th scope="row"
                className={`sticky left-0 z-10 bg-(--color-surface) p-2 text-left font-medium ${
                  row.id === null ? 'text-(--color-warn)' : ''}`}>
                {row.name}
                <span className="block text-xs font-normal text-(--color-ink-muted)">{row.total} Termine</span>
              </th>
              {row.byDay.map((cell, i) => (
                <td key={i} className="p-1.5">
                  <div className="space-y-1">
                    {cell.map((a) => <ApptCard key={a.taskId} a={a} />)}
                  </div>
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function DayList({ board }: { board: ReturnType<typeof buildBoard> }) {
  return (
    <div className="mt-4 space-y-3">
      {board.map((row) => (
        <article key={row.id ?? '∅'}
          className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3">
          <h2 className={`font-semibold ${row.id === null ? 'text-(--color-warn)' : ''}`}>
            {row.name}
            <span className="ml-2 text-xs font-normal text-(--color-ink-muted)">{row.byDay[0].length} Termine</span>
          </h2>
          {row.byDay[0].length === 0
            ? <p className="mt-1 text-sm text-(--color-ink-muted)">Frei — keine Termine.</p>
            : (
              <div className="mt-2 grid gap-2 sm:grid-cols-2 lg:grid-cols-3">
                {row.byDay[0].map((a) => <ApptCard key={a.taskId} a={a} />)}
              </div>
            )}
        </article>
      ))}
    </div>
  )
}
