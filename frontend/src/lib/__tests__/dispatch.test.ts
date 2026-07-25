import { describe, expect, it } from 'vitest'
import type { MaintenanceTask, Technician } from '../../api/types'
import type { TaskStatus } from '../ampel'
import { addDays, buildBoard, dayKey, startOfWeekMonday } from '../dispatch'

const TECHS: Technician[] = [{ id: 't1', name: 'Anton' }, { id: 't2', name: 'Berta' }]

// Slots bewusst OHNE „Z" (lokale Zeit) ⇒ getDate/getHours sind TZ-unabhängig stabil.
const task = (o: Partial<MaintenanceTask>): MaintenanceTask => ({
  id: crypto.randomUUID(), assetLabel: 'Therme', customerName: 'Kunde', postalCode: '20095',
  city: 'HH', status: 'scheduled' as TaskStatus, dueFrom: '2026-07-01', dueUntil: '2026-07-31',
  technicianId: null, scheduledStart: null, scheduledEnd: null, ...o,
})

const monday = startOfWeekMonday(new Date(2026, 6, 22))   // Mittwoch 2026-07-22 ⇒ Montag 2026-07-20
const week = Array.from({ length: 7 }, (_, i) => addDays(monday, i))

describe('startOfWeekMonday', () => {
  it('liefert den Montag der Woche', () => {
    expect(dayKey(monday)).toBe('2026-07-20')
    expect(dayKey(startOfWeekMonday(new Date(2026, 6, 20)))).toBe('2026-07-20')   // Montag bleibt
    expect(dayKey(startOfWeekMonday(new Date(2026, 6, 26)))).toBe('2026-07-20')   // Sonntag ⇒ selber Montag
  })
})

describe('buildBoard', () => {
  it('gruppiert je Techniker+Tag, sortiert nach Uhrzeit, mit Nicht-zugewiesen-Zeile', () => {
    const tasks = [
      task({ technicianId: 't1', scheduledStart: '2026-07-20T09:00:00' }),
      task({ technicianId: 't1', scheduledStart: '2026-07-20T08:00:00' }),   // früher ⇒ zuerst
      task({ technicianId: 't2', status: 'confirmed', scheduledStart: '2026-07-22T10:00:00' }),
      task({ technicianId: null, scheduledStart: '2026-07-21T07:00:00' }),   // ⇒ Nicht zugewiesen
      task({ technicianId: 't1', status: 'due', scheduledStart: null }),      // kein Slot ⇒ raus
      task({ technicianId: 't1', status: 'cancelled', scheduledStart: '2026-07-20T11:00:00' }), // Status raus
      task({ technicianId: 't1', scheduledStart: '2026-07-27T08:00:00' }),   // nächste Woche ⇒ raus
    ]
    const board = buildBoard(tasks, TECHS, week)

    expect(board.map((r) => r.name)).toEqual(['Anton', 'Berta', 'Nicht zugewiesen'])
    // Anton: Montag (Index 0) zwei Termine, nach Uhrzeit sortiert.
    expect(board[0].byDay[0].map((a) => a.timeLabel)).toEqual(['08:00', '09:00'])
    expect(board[0].total).toBe(2)
    // Berta: Mittwoch (Index 2) ein Termin.
    expect(board[1].byDay[2]).toHaveLength(1)
    expect(board[1].byDay[2][0].customerName).toBe('Kunde')
    // Nicht zugewiesen: Dienstag (Index 1).
    expect(board[2].id).toBeNull()
    expect(board[2].byDay[1]).toHaveLength(1)
  })

  it('zeigt leere Techniker-Zeilen, aber KEINE Nicht-zugewiesen-Zeile ohne Inhalt', () => {
    const board = buildBoard([task({ technicianId: 't1', scheduledStart: '2026-07-20T08:00:00' })], TECHS, week)
    expect(board.map((r) => r.name)).toEqual(['Anton', 'Berta'])   // beide da, kein „Nicht zugewiesen"
    expect(board[1].total).toBe(0)                                 // Berta leer, aber sichtbar
  })

  it('Termin eines unbekannten (entfernten) Technikers landet unter Nicht zugewiesen', () => {
    const board = buildBoard(
      [task({ technicianId: 't-weg', scheduledStart: '2026-07-20T08:00:00' })], TECHS, week)
    expect(board.at(-1)!.id).toBeNull()
    expect(board.at(-1)!.total).toBe(1)
  })
})
