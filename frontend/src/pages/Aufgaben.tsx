// AP 4.4 (Liste "Fällige Wartungen") + AP 5.2 (Filter, Mehrfachauswahl, Zuweisen).
// AP 5.3 Terminierung mit Datum: die ausgewählten Wartungen werden dem Techniker
// als Anschlusstermine (halboffen [Start,Ende), back-to-back) in den Tag gelegt.
// Terminkonflikte beim Techniker BLOCKIEREN hart (Migration 017 verbietet
// Doppelbuchung physisch — kein Override); der Report zeigt die Kollision.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useMemo, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { protocolsApi, tasksApi } from '../api'
import { useAuth } from '../auth/AuthContext'
import { ApiError } from '../api/http/client'
import type {
  BulkItemOutcome, BulkScheduleItem, BulkScheduleOutcome, MaintenanceTask,
} from '../api/types'
import { ampelClass, ampelFor, statusLabel, type TaskStatus } from '../lib/ampel'
import { localDay, slotIso } from '../lib/plan'

const OFFEN: TaskStatus[] = ['due', 'scheduled', 'confirmed', 'in_progress', 'postponed']

const fmtSlot = (iso: string) =>
  new Date(iso).toLocaleString('de-DE',
    { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })

export default function Aufgaben() {
  const TODAY = localDay(new Date())   // lokaler Tag im Render (kein Modul-Konstant, das über Mitternacht veraltet)
  const qc = useQueryClient()
  const { isOffice } = useAuth()   // Zuweisen/Terminieren ist Büro/Dispo (ADR-0014); „Wartung starten" bleibt Feldarbeit
  const navigate = useNavigate()
  const { data: tasks } = useQuery({ queryKey: ['tasks'], queryFn: tasksApi.list })
  const { data: techniker } = useQuery({ queryKey: ['technicians'], queryFn: tasksApi.technicians })
  const [starting, setStarting] = useState<string | null>(null)

  // Direktstart (Ein-Personen-Betrieb): Wartung ohne Techniker-Umweg aus der
  // Aufgabenliste beginnen. Wiedereinstieg zuerst (laufender Entwurf), sonst neu.
  async function starten(task: MaintenanceTask) {
    setStarting(task.id)
    try {
      const laufend = await protocolsApi.findDraftByTask(task.id)
      const p = laufend ?? await protocolsApi.start(task.id, crypto.randomUUID())
      navigate(`/protokoll/${p.id}`)
    } finally {
      setStarting(null)
    }
  }

  const [statusFilter, setStatusFilter] = useState<'alle' | 'offen' | TaskStatus>('offen')
  const [monatFilter, setMonatFilter] = useState('alle')
  const [plzFilter, setPlzFilter] = useState('')
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [zielTechniker, setZielTechniker] = useState('')
  const [report, setReport] = useState<BulkItemOutcome[] | null>(null)
  const [aktionsFehler, setAktionsFehler] = useState<string | null>(null)

  // Terminierung mit Datum
  const [datum, setDatum] = useState(TODAY)
  const [startzeit, setStartzeit] = useState('08:00')
  const [dauer, setDauer] = useState(60)
  const [schedReport, setSchedReport] = useState<BulkScheduleOutcome[] | null>(null)

  const monate = useMemo(
    () => [...new Set((tasks ?? []).map((t) => t.dueFrom.slice(0, 7)))].sort(),
    [tasks],
  )

  const gefiltert = useMemo(() => (tasks ?? []).filter((t) =>
    (statusFilter === 'alle' || (statusFilter === 'offen'
      ? OFFEN.includes(t.status) : t.status === statusFilter))
    && (monatFilter === 'alle' || t.dueFrom.startsWith(monatFilter))
    && (plzFilter === '' || t.postalCode.startsWith(plzFilter.trim())),
  ), [tasks, statusFilter, monatFilter, plzFilter])

  // Reihenfolge der Slot-Vergabe = Anzeigereihenfolge der Auswahl (stabil).
  const ausgewaehlt = useMemo(
    () => gefiltert.filter((t) => selected.has(t.id)),
    [gefiltert, selected],
  )

  // Gesamt-Fehler (Netz/500) einer Aktion — sonst scheiterten sie STILL
  // (die Reports zeigen nur Teilfehler pro Position).
  const fehlschlag = (e: unknown) =>
    setAktionsFehler(e instanceof ApiError ? e.message : 'Aktion fehlgeschlagen (Verbindungsproblem).')

  const zuweisen = useMutation({
    // Dieselbe Menge wie „Terminieren": nur die aktuell sichtbaren Ausgewählten
    // (sonst betrifft „Zuweisen" auch ausgeblendete Aufgaben — divergenter Umfang).
    mutationFn: () => tasksApi.bulkAssign(ausgewaehlt.map((t) => t.id), zielTechniker),
    onSuccess: (r) => {
      setSchedReport(null); setAktionsFehler(null)
      setReport(r)
      setSelected(new Set(r.filter((i) => !i.success).map((i) => i.taskId)))
      qc.invalidateQueries({ queryKey: ['tasks'] })
    },
    onError: fehlschlag,
  })

  const terminieren = useMutation({
    mutationFn: () => {
      const items: BulkScheduleItem[] = ausgewaehlt.map((t, i) => {
        const { start, end } = slotIso(datum, startzeit, i * dauer, dauer)
        return { taskId: t.id, technicianId: zielTechniker, start, end }
      })
      return tasksApi.bulkSchedule(items)
    },
    onSuccess: (r) => {
      setReport(null); setAktionsFehler(null)
      setSchedReport(r)
      setSelected(new Set(r.filter((i) => !i.success).map((i) => i.taskId)))
      qc.invalidateQueries({ queryKey: ['tasks'] })
    },
    onError: fehlschlag,
  })

  const toggle = (id: string) => {
    const next = new Set(selected)
    if (next.has(id)) next.delete(id); else next.add(id)
    setSelected(next)
  }
  const alleSichtbaren = () =>
    setSelected(ausgewaehlt.length === gefiltert.length
      ? new Set() : new Set(gefiltert.map((t) => t.id)))

  const techName = (id: string | null) =>
    techniker?.find((t) => t.id === id)?.name ?? '—'
  const sel = 'rounded border border-(--color-line) bg-(--color-surface-raised) px-2 py-2 text-sm'
  const laufend = zuweisen.isPending || terminieren.isPending

  return (
    <section>
      <h1 className="text-xl font-semibold">Aufgaben</h1>

      <div className="mt-4 flex flex-wrap gap-2">
        <select className={sel} value={statusFilter}
          onChange={(e) => setStatusFilter(e.target.value as typeof statusFilter)}>
          <option value="offen">Status: offen</option>
          <option value="alle">Status: alle</option>
          {(Object.keys(statusLabel) as TaskStatus[]).map((s) => (
            <option key={s} value={s}>{statusLabel[s]}</option>
          ))}
        </select>
        <select className={sel} value={monatFilter} onChange={(e) => setMonatFilter(e.target.value)}>
          <option value="alle">Monat: alle</option>
          {monate.map((m) => <option key={m} value={m}>{m}</option>)}
        </select>
        <input className={sel} placeholder="PLZ beginnt mit …" value={plzFilter}
          onChange={(e) => setPlzFilter(e.target.value)} />
      </div>

      {isOffice && ausgewaehlt.length > 0 && (
        <div className="mt-3 space-y-3 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3 text-sm">
          <div className="flex flex-wrap items-center gap-2">
            {/* Zähler = sichtbare Ausgewählte (= worauf beide Aktionen wirken). */}
            <span className="font-medium">{ausgewaehlt.length} ausgewählt</span>
            <select className={sel} value={zielTechniker}
              onChange={(e) => setZielTechniker(e.target.value)}>
              <option value="">Techniker wählen …</option>
              {techniker?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
            </select>
            <button
              disabled={zielTechniker === '' || laufend}
              onClick={() => zuweisen.mutate()}
              className="rounded border border-(--color-line) px-3 py-2 font-medium disabled:opacity-40">
              Nur zuweisen
            </button>
          </div>

          {/* Terminierung mit Datum: Slots werden ab Startzeit lückenlos gelegt. */}
          <div className="flex flex-wrap items-center gap-2 border-t border-(--color-line) pt-3">
            <span className="text-(--color-ink-muted)">Termin:</span>
            <input type="date" className={sel} value={datum}
              onChange={(e) => setDatum(e.target.value)} aria-label="Datum" />
            <input type="time" className={sel} value={startzeit}
              onChange={(e) => setStartzeit(e.target.value)} aria-label="Startzeit" />
            <select className={sel} value={dauer}
              onChange={(e) => setDauer(Number(e.target.value))} aria-label="Dauer je Wartung">
              <option value={60}>60 Min</option>
              <option value={90}>90 Min</option>
              <option value={120}>120 Min</option>
            </select>
            <button
              disabled={zielTechniker === '' || laufend}
              onClick={() => terminieren.mutate()}
              className="rounded bg-(--color-accent) px-3 py-2 font-medium text-(--color-accent-ink) disabled:opacity-40">
              Terminieren
            </button>
          </div>
          {ausgewaehlt.length > 1 && zielTechniker !== '' && (
            <p className="text-xs text-(--color-ink-muted)">
              {ausgewaehlt.length} Wartungen als Anschlusstermine ab {startzeit} Uhr
              ({dauer} Min je Wartung) für {techName(zielTechniker)}.
            </p>
          )}
        </div>
      )}

      {aktionsFehler && (
        <p role="alert" className="mt-3 rounded-lg border border-(--color-overdue) bg-(--color-surface-raised) p-3 text-sm text-(--color-overdue)">
          {aktionsFehler}
        </p>
      )}

      {report && (
        <div className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3 text-sm">
          <p className="font-medium">
            {report.filter((i) => i.success).length} zugewiesen,{' '}
            {report.filter((i) => !i.success).length} fehlgeschlagen.
          </p>
          {report.filter((i) => !i.success).map((i) => (
            <p key={i.taskId} className="mt-1 text-(--color-overdue)">
              {(tasks ?? []).find((t) => t.id === i.taskId)?.assetLabel ?? i.taskId}: {i.error}
            </p>
          ))}
          <button onClick={() => setReport(null)}
            className="mt-2 text-(--color-ink-muted) hover:underline">Ausblenden</button>
        </div>
      )}

      {schedReport && (
        <div className="mt-3 rounded-lg border border-(--color-line) bg-(--color-surface-raised) p-3 text-sm">
          <p className="font-medium">
            {schedReport.filter((i) => i.success).length} terminiert,{' '}
            {schedReport.filter((i) => !i.success).length} fehlgeschlagen.
          </p>
          {schedReport.filter((i) => !i.success).map((i) => {
            const name = (tasks ?? []).find((t) => t.id === i.taskId)?.assetLabel ?? i.taskId
            const konflikte = i.conflicts.map((c) =>
              (tasks ?? []).find((t) => t.id === c.existingTaskId)?.assetLabel
              ?? c.existingTaskId).join(', ')
            return (
              <p key={i.taskId} className="mt-1 text-(--color-overdue)">
                {name}: {i.error}
                {konflikte && <span className="text-(--color-ink-muted)"> (kollidiert mit: {konflikte})</span>}
              </p>
            )
          })}
          <button onClick={() => setSchedReport(null)}
            className="mt-2 text-(--color-ink-muted) hover:underline">Ausblenden</button>
        </div>
      )}

      <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line) bg-(--color-surface-raised)">
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
              <th className="p-3">
                {isOffice && (
                  <input type="checkbox" aria-label="Alle sichtbaren auswählen"
                    checked={gefiltert.length > 0 && ausgewaehlt.length === gefiltert.length}
                    onChange={alleSichtbaren} />
                )}
              </th>
              <th className="p-3 font-medium">Anlage / Kunde</th>
              <th className="p-3 font-medium">Fällig</th>
              <th className="hidden p-3 font-medium md:table-cell">PLZ / Ort</th>
              <th className="p-3 font-medium">Status</th>
              <th className="hidden p-3 font-medium md:table-cell">Techniker / Termin</th>
              <th className="p-3" />
            </tr>
          </thead>
          <tbody>
            {gefiltert.length === 0 && (
              <tr><td className="p-3 text-(--color-ink-muted)" colSpan={7}>
                Keine Aufgaben für diese Filter.
              </td></tr>
            )}
            {gefiltert.map((t) => {
              const a = ampelFor(t.status, t.dueUntil, t.dueFrom, TODAY)
              return (
                <tr key={t.id} className="border-b border-(--color-line) last:border-0">
                  <td className="p-3">
                    {isOffice && (
                      <input type="checkbox" checked={selected.has(t.id)}
                        onChange={() => toggle(t.id)} aria-label={`${t.assetLabel} auswählen`} />
                    )}
                  </td>
                  <td className="p-3">
                    <span className="font-medium">{t.assetLabel}</span>
                    <span className="block text-(--color-ink-muted)">{t.customerName}</span>
                  </td>
                  <td className="p-3">
                    <span className={`plakette ${ampelClass[a]}`}>
                      {t.dueFrom.slice(5, 7)}/{t.dueFrom.slice(2, 4)}
                    </span>
                  </td>
                  <td className="hidden p-3 text-(--color-ink-muted) md:table-cell">
                    {t.postalCode} {t.city}
                  </td>
                  <td className={`p-3 ${a === 'overdue' ? 'font-medium text-(--color-overdue)' : ''}`}>
                    {a === 'overdue' ? 'Überfällig' : statusLabel[t.status]}
                  </td>
                  <td className="hidden p-3 text-(--color-ink-muted) md:table-cell">
                    {techName(t.technicianId)}
                    {t.scheduledStart && (
                      <span className="block text-xs">{fmtSlot(t.scheduledStart)} Uhr</span>
                    )}
                  </td>
                  <td className="p-3 text-right whitespace-nowrap">
                    {t.status !== 'completed' && (
                      <button disabled={starting === t.id} onClick={() => starten(t)}
                        className="rounded bg-(--color-accent) px-3 py-1.5 text-xs font-semibold text-(--color-accent-ink) disabled:opacity-40">
                        {t.status === 'in_progress' ? 'Fortsetzen' : 'Wartung starten'}
                      </button>
                    )}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
    </section>
  )
}
