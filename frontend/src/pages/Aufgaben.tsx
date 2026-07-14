// AP 4.4 (Liste "Fällige Wartungen") + AP 5.2 (Filter, Mehrfachauswahl, Zuweisen).
// MVP-Disziplin laut Plan: Checkboxen + Dropdown — kein Drag & Drop, keine Karte.
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useMemo, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { protocolsApi, tasksApi } from '../api'
import type { BulkItemOutcome, MaintenanceTask } from '../api/types'
import { ampelClass, ampelFor, statusLabel, type TaskStatus } from '../lib/ampel'

const TODAY = new Date().toISOString().slice(0, 10)
const OFFEN: TaskStatus[] = ['due', 'scheduled', 'confirmed', 'in_progress', 'postponed']

export default function Aufgaben() {
  const qc = useQueryClient()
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

  const zuweisen = useMutation({
    mutationFn: () => tasksApi.bulkAssign([...selected], zielTechniker),
    onSuccess: (r) => {
      setReport(r)
      setSelected(new Set(r.filter((i) => !i.success).map((i) => i.taskId)))
      qc.invalidateQueries({ queryKey: ['tasks'] })
    },
  })

  const toggle = (id: string) => {
    const next = new Set(selected)
    if (next.has(id)) next.delete(id); else next.add(id)
    setSelected(next)
  }
  const alleSichtbaren = () =>
    setSelected(selected.size === gefiltert.length
      ? new Set() : new Set(gefiltert.map((t) => t.id)))

  const techName = (id: string | null) =>
    techniker?.find((t) => t.id === id)?.name ?? '—'
  const sel = 'rounded border border-(--color-line) bg-(--color-surface-raised) px-2 py-2 text-sm'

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

      {selected.size > 0 && (
        <div className="mt-3 flex flex-wrap items-center gap-2 rounded-lg border border-(--color-accent) bg-(--color-surface-raised) p-3 text-sm">
          <span className="font-medium">{selected.size} ausgewählt</span>
          <select className={sel} value={zielTechniker}
            onChange={(e) => setZielTechniker(e.target.value)}>
            <option value="">Techniker wählen …</option>
            {techniker?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
          </select>
          <button
            disabled={zielTechniker === '' || zuweisen.isPending}
            onClick={() => zuweisen.mutate()}
            className="rounded bg-(--color-accent) px-3 py-2 font-medium text-(--color-accent-ink) disabled:opacity-40">
            Zuweisen
          </button>
        </div>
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

      <div className="mt-4 overflow-x-auto rounded-lg border border-(--color-line) bg-(--color-surface-raised)">
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b border-(--color-line) text-left text-(--color-ink-muted)">
              <th className="p-3">
                <input type="checkbox" aria-label="Alle sichtbaren auswählen"
                  checked={gefiltert.length > 0 && selected.size === gefiltert.length}
                  onChange={alleSichtbaren} />
              </th>
              <th className="p-3 font-medium">Anlage / Kunde</th>
              <th className="p-3 font-medium">Fällig</th>
              <th className="hidden p-3 font-medium md:table-cell">PLZ / Ort</th>
              <th className="p-3 font-medium">Status</th>
              <th className="hidden p-3 font-medium md:table-cell">Techniker</th>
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
                    <input type="checkbox" checked={selected.has(t.id)}
                      onChange={() => toggle(t.id)} aria-label={`${t.assetLabel} auswählen`} />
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
