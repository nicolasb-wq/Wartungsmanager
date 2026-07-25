// C4 (ADR-0059) — Einsatzplan „wer hat wann was". REINE Logik (unit-getestet): baut aus
// den vorhandenen Aufgaben (mit Techniker + Termin-Slot) ein Raster Techniker × Tage.
// Kein neuer Endpunkt, keine Datenmodell-Änderung — nur eine Sicht auf tasksApi.list().
import type { MaintenanceTask, Technician } from '../api/types'
import type { TaskStatus } from './ampel'

/** Ein Termin im Plan (aufbereitet fürs Anzeigen). */
export interface DispatchAppt {
  taskId: string
  start: Date
  timeLabel: string        // „08:00" (lokale Uhrzeit)
  customerName: string
  assetLabel: string
  city: string
  status: TaskStatus
}

/** Eine Zeile im Plan: ein Techniker (oder „Nicht zugewiesen"), Termine je Tag. */
export interface DispatchRow {
  id: string | null        // null = „Nicht zugewiesen"
  name: string
  byDay: DispatchAppt[][]  // parallel zu den übergebenen Tagen
  total: number
}

// Nur Aufgaben mit einem Slot UND terminlich relevantem Status erscheinen im Plan
// (due/postponed ohne Slot sind noch nicht „wann"). Storniert/… bleibt draußen.
const BOARD_STATUS: readonly TaskStatus[] = ['scheduled', 'confirmed', 'in_progress', 'completed', 'failed']

/** Montag 00:00 (lokal) der Woche, die <paramref d/> enthält. */
export function startOfWeekMonday(d: Date): Date {
  const x = new Date(d.getFullYear(), d.getMonth(), d.getDate())   // Mitternacht lokal
  const dow = (x.getDay() + 6) % 7                                  // Mo=0 … So=6
  x.setDate(x.getDate() - dow)
  return x
}

/** Neues Datum um <paramref n/> Tage verschoben (Mitternacht lokal). */
export function addDays(d: Date, n: number): Date {
  return new Date(d.getFullYear(), d.getMonth(), d.getDate() + n)
}

/** Tages-Schlüssel „YYYY-MM-DD" aus der LOKALEN Datumssicht (zum Gruppieren). */
export function dayKey(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`
}

function hhmm(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0')
  return `${p(d.getHours())}:${p(d.getMinutes())}`
}

/**
 * Baut das Raster: je aktivem Techniker (in Eingangsreihenfolge) eine Zeile mit den Terminen
 * je Tag (nach Uhrzeit sortiert). Terminierte Aufgaben ohne Techniker (oder mit unbekanntem)
 * landen in einer Zeile „Nicht zugewiesen", die NUR erscheint, wenn sie belegt ist.
 */
export function buildBoard(
  tasks: MaintenanceTask[], technicians: Technician[], days: Date[],
): DispatchRow[] {
  const dayIndex = new Map(days.map((d, i) => [dayKey(d), i]))
  const empty = (): DispatchAppt[][] => days.map(() => [])

  const rows = new Map<string | null, DispatchRow>()
  for (const t of technicians)
    rows.set(t.id, { id: t.id, name: t.name, byDay: empty(), total: 0 })

  for (const task of tasks) {
    if (!task.scheduledStart || !BOARD_STATUS.includes(task.status)) continue
    const start = new Date(task.scheduledStart)
    const idx = dayIndex.get(dayKey(start))
    if (idx === undefined) continue   // außerhalb des angezeigten Zeitraums

    let row = task.technicianId ? rows.get(task.technicianId) : undefined
    if (!row) {   // ohne (oder unbekannter) Techniker ⇒ „Nicht zugewiesen"
      row = rows.get(null)
      if (!row) { row = { id: null, name: 'Nicht zugewiesen', byDay: empty(), total: 0 }; rows.set(null, row) }
    }
    row.byDay[idx].push({
      taskId: task.id, start, timeLabel: hhmm(start),
      customerName: task.customerName, assetLabel: task.assetLabel, city: task.city, status: task.status,
    })
    row.total++
  }

  for (const row of rows.values())
    for (const cell of row.byDay) cell.sort((a, b) => a.start.getTime() - b.start.getTime())

  const ordered = technicians.map((t) => rows.get(t.id)!).filter(Boolean)
  const unassigned = rows.get(null)
  if (unassigned && unassigned.total > 0) ordered.push(unassigned)
  return ordered
}
