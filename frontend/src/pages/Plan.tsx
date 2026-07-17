// Technikerkalender — Tages- und Wochenansicht („wer hat wann was"). Nutzt die
// jetzt im TaskDto sichtbaren Slots (scheduledStart/End). Tagesansicht: pro
// Techniker die nach Uhrzeit sortierte Agenda, jeder Termin per Klick
// umterminierbar (dieselbe Konfliktprüfung wie die Batch-Terminierung; Migration
// 017 blockt Überlappungen hart, kein Override). Wochenansicht: Mo–So-Überblick je
// Techniker, ein Klick auf einen Tag springt in dessen Tagesansicht.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { tasksApi } from '../api'
import type { BulkScheduleOutcome } from '../api/types'
import { statusLabel } from '../lib/ampel'
import {
  bookedMinutes, durationMinutes, formatHours, localDay, localTime, shiftDay, slotIso,
  termineFor, utilizationPct, weekDays, weekdayLabel, type Termin,
} from '../lib/plan'

const HEUTE = localDay(new Date())

// Auslastungsbalken: Anteil belegter Zeit am 8-h-Richttag. > 100 % = Überbuchung
// (rot), knapp voll = warn, sonst Akzent. Nur ein Indikator, kein hartes Limit.
function Auslastung({ min, className = '' }: { min: number; className?: string }) {
  const pct = utilizationPct(min)
  const farbe = pct > 100 ? 'var(--color-overdue)' : pct > 85 ? 'var(--color-warn)' : 'var(--color-accent)'
  return (
    <div className={`h-1.5 rounded bg-(--color-line) ${className}`}
      title={`${pct} % von 8 h (${formatHours(min)})`}>
      <div className="h-full rounded" style={{ width: `${Math.min(100, pct)}%`, background: farbe }} />
    </div>
  )
}

interface EditState {
  taskId: string
  datum: string
  startzeit: string
  dauer: number
  technicianId: string
  fehler: string | null
}

export default function Plan() {
  const qc = useQueryClient()
  const { data: tasks } = useQuery({ queryKey: ['tasks'], queryFn: tasksApi.list })
  const { data: techniker } = useQuery({ queryKey: ['technicians'], queryFn: tasksApi.technicians })
  const [ansicht, setAnsicht] = useState<'tag' | 'woche'>('tag')
  const [tag, setTag] = useState(HEUTE)
  const [edit, setEdit] = useState<EditState | null>(null)

  const verschieben = useMutation({
    mutationFn: (e: EditState) => {
      const { start, end } = slotIso(e.datum, e.startzeit, 0, e.dauer)
      return tasksApi.bulkSchedule([
        { taskId: e.taskId, technicianId: e.technicianId, start, end }])
    },
    onSuccess: (r: BulkScheduleOutcome[], e) => {
      const o = r[0]
      if (o?.success) {
        setEdit(null)
        qc.invalidateQueries({ queryKey: ['tasks'] })
      } else {
        const kollidiert = (o?.conflicts ?? [])
          .map((c) => (tasks ?? []).find((t) => t.id === c.existingTaskId)?.assetLabel ?? '')
          .filter(Boolean).join(', ')
        setEdit({ ...e, fehler: (o?.error ?? 'Terminierung fehlgeschlagen.')
          + (kollidiert ? ` (kollidiert mit: ${kollidiert})` : '') })
      }
    },
  })

  const startEdit = (t: Termin, technicianId: string) => setEdit({
    taskId: t.task.id, datum: localDay(t.start), startzeit: localTime(t.start),
    dauer: durationMinutes(t), technicianId, fehler: null,
  })
  const springeZuTag = (d: string) => { setTag(d); setAnsicht('tag') }

  const sel = 'rounded border border-(--color-line) bg-(--color-surface-raised) px-2 py-2 text-sm'
  const schritt = ansicht === 'woche' ? 7 : 1
  const tage = ansicht === 'woche' ? weekDays(tag) : [tag]
  const alleTermine = (techniker ?? []).reduce((n, tk) =>
    n + tage.reduce((s, d) => s + termineFor(tasks ?? [], tk.id, d).length, 0), 0)

  const toggle = (v: 'tag' | 'woche', label: string) => (
    <button onClick={() => setAnsicht(v)}
      className={`rounded px-3 py-1.5 text-sm ${ansicht === v
        ? 'bg-(--color-accent) font-medium text-(--color-accent-ink)'
        : 'border border-(--color-line) text-(--color-ink-muted)'}`}>
      {label}
    </button>
  )

  return (
    <section>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
          <h1 className="text-xl font-semibold">Plan</h1>
          <div className="flex gap-1">{toggle('tag', 'Tag')}{toggle('woche', 'Woche')}</div>
        </div>
        <div className="flex items-center gap-2">
          <button onClick={() => setTag(shiftDay(tag, -schritt))} aria-label="Zurück"
            className="rounded border border-(--color-line) px-2 py-1.5 text-sm">‹</button>
          <input type="date" className={sel} value={tag}
            onChange={(e) => setTag(e.target.value)} aria-label="Tag" />
          <button onClick={() => setTag(shiftDay(tag, schritt))} aria-label="Vor"
            className="rounded border border-(--color-line) px-2 py-1.5 text-sm">›</button>
          <button onClick={() => setTag(HEUTE)}
            className="rounded border border-(--color-line) px-3 py-1.5 text-sm">Heute</button>
        </div>
      </div>

      {(techniker ?? []).length === 0 && (
        <p className="mt-4 text-(--color-ink-muted)">
          Noch keine Techniker. Unter „Einstellungen → Benutzer" anlegen.
        </p>
      )}
      {(techniker ?? []).length > 0 && alleTermine === 0 && (
        <p className="mt-4 text-(--color-ink-muted)">
          Keine Termine in {ansicht === 'woche' ? 'dieser Woche' : 'an diesem Tag'}.
        </p>
      )}

      {ansicht === 'tag' ? (
        <div className="mt-4 grid gap-4 md:grid-cols-2 xl:grid-cols-3">
          {(techniker ?? []).map((tk) => {
            const termine = termineFor(tasks ?? [], tk.id, tag)
            const belegt = bookedMinutes(termine)
            return (
              <div key={tk.id}
                className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3">
                <div className="border-b border-(--color-line) pb-2">
                  <div className="flex items-center justify-between">
                    <span className="font-medium">{tk.name}</span>
                    <span className="text-xs text-(--color-ink-muted)">
                      {termine.length === 0 ? 'frei'
                        : `${termine.length} Termin${termine.length > 1 ? 'e' : ''} · ${formatHours(belegt)}`}
                    </span>
                  </div>
                  {termine.length > 0 && <Auslastung min={belegt} className="mt-2" />}
                </div>
                <div className="mt-2 space-y-2">
                  {termine.length === 0 && <p className="text-sm text-(--color-ink-muted)">—</p>}
                  {termine.map((t) => (
                    <div key={t.task.id} className="rounded border border-(--color-line) p-2 text-sm">
                      <div className="flex items-baseline justify-between gap-2">
                        <span className="font-medium tabular-nums">
                          {localTime(t.start)}–{localTime(t.end)}
                        </span>
                        <span className="text-xs text-(--color-ink-muted)">{statusLabel[t.task.status]}</span>
                      </div>
                      <span className="block">{t.task.assetLabel}</span>
                      <span className="block text-(--color-ink-muted)">
                        {t.task.customerName} · {t.task.postalCode} {t.task.city}
                      </span>

                      {edit?.taskId === t.task.id ? (
                        <div className="mt-2 space-y-2 border-t border-(--color-line) pt-2">
                          <div className="flex flex-wrap gap-2">
                            <input type="date" className={sel} value={edit.datum}
                              onChange={(e) => setEdit({ ...edit, datum: e.target.value, fehler: null })}
                              aria-label="Neues Datum" />
                            <input type="time" className={sel} value={edit.startzeit}
                              onChange={(e) => setEdit({ ...edit, startzeit: e.target.value, fehler: null })}
                              aria-label="Neue Startzeit" />
                            <select className={sel} value={edit.dauer}
                              onChange={(e) => setEdit({ ...edit, dauer: Number(e.target.value), fehler: null })}
                              aria-label="Dauer">
                              <option value={60}>60 Min</option>
                              <option value={90}>90 Min</option>
                              <option value={120}>120 Min</option>
                            </select>
                            <select className={sel} value={edit.technicianId}
                              onChange={(e) => setEdit({ ...edit, technicianId: e.target.value, fehler: null })}
                              aria-label="Techniker">
                              {techniker?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
                            </select>
                          </div>
                          {edit.fehler && <p className="text-xs text-(--color-overdue)">{edit.fehler}</p>}
                          <div className="flex gap-2">
                            <button disabled={verschieben.isPending}
                              onClick={() => verschieben.mutate(edit)}
                              className="rounded bg-(--color-accent) px-3 py-1.5 text-xs font-semibold text-(--color-accent-ink) disabled:opacity-40">
                              Speichern
                            </button>
                            <button onClick={() => setEdit(null)}
                              className="rounded border border-(--color-line) px-3 py-1.5 text-xs">
                              Abbrechen
                            </button>
                          </div>
                        </div>
                      ) : (
                        t.task.status !== 'completed' && (
                          <button onClick={() => startEdit(t, tk.id)}
                            className="mt-2 text-xs text-(--color-accent) hover:underline">
                            Verschieben
                          </button>
                        )
                      )}
                    </div>
                  ))}
                </div>
              </div>
            )
          })}
        </div>
      ) : (
        <div className="mt-4 space-y-4">
          {(techniker ?? []).map((tk) => {
            const wocheMin = weekDays(tag).reduce(
              (s, d) => s + bookedMinutes(termineFor(tasks ?? [], tk.id, d)), 0)
            return (
              <div key={tk.id}
                className="rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3">
                <div className="flex items-center justify-between">
                  <span className="font-medium">{tk.name}</span>
                  <span className="text-xs text-(--color-ink-muted)">
                    {formatHours(wocheMin)} / Woche
                  </span>
                </div>
                <div className="mt-2 grid grid-cols-2 gap-2 sm:grid-cols-4 lg:grid-cols-7">
                  {weekDays(tag).map((d) => {
                    const termine = termineFor(tasks ?? [], tk.id, d)
                    const belegt = bookedMinutes(termine)
                    return (
                      <button key={d} onClick={() => springeZuTag(d)}
                        className={`rounded border p-2 text-left text-xs ${d === HEUTE
                          ? 'border-(--color-accent)' : 'border-(--color-line)'}`}>
                        <div className="flex items-baseline justify-between">
                          <span className="font-medium">{weekdayLabel(d)}</span>
                          <span className="text-(--color-ink-muted)">{d.slice(8, 10)}.{d.slice(5, 7)}.</span>
                        </div>
                        {termine.length > 0 && <Auslastung min={belegt} className="mt-1" />}
                        <div className="mt-1 space-y-1">
                          {termine.length === 0 && <span className="text-(--color-ink-muted)">—</span>}
                          {termine.map((t) => (
                            <div key={t.task.id} className="truncate">
                              <span className="tabular-nums text-(--color-ink-muted)">{localTime(t.start)}</span>{' '}
                              {t.task.assetLabel}
                            </div>
                          ))}
                        </div>
                      </button>
                    )
                  })}
                </div>
              </div>
            )
          })}
        </div>
      )}
    </section>
  )
}
