// @vitest-environment node
import { describe, expect, it } from 'vitest'
import {
  createOfflineTasks, overlayReschedules, pendingTaskIds, type TaskRescheduleEntry,
} from '../offlineTasks'
import { ApiError } from '../../api/http/client'
import { MemoryStore } from '../idb'
import type { BulkScheduleItem, BulkScheduleOutcome, MaintenanceTask, TasksApi } from '../../api/types'

const task = (over: Partial<MaintenanceTask> = {}): MaintenanceTask => ({
  id: 't1', assetLabel: 'Therme', customerName: 'K', postalCode: '20095', city: 'HH',
  status: 'due', dueFrom: '2026-07-01', dueUntil: '2026-07-31',
  technicianId: null, scheduledStart: null, scheduledEnd: null, ...over,
})

const item = (over: Partial<BulkScheduleItem> = {}): BulkScheduleItem => ({
  taskId: 't1', technicianId: 'tech-1',
  start: '2026-07-20T08:00:00Z', end: '2026-07-20T09:00:00Z', ...over,
})

// „Server" = frei steuerbares reschedule + Netz-Schalter (offline ⇒ ApiError(0)).
function makeBase(impl: (i: BulkScheduleItem) => Promise<BulkScheduleOutcome>) {
  let offline = false
  const base = {
    reschedule: (i: BulkScheduleItem) =>
      offline ? Promise.reject(new ApiError(0, 'net')) : impl(i),
  } as unknown as TasksApi
  return { base, setOffline: (v: boolean) => { offline = v } }
}
const ok = (i: BulkScheduleItem): Promise<BulkScheduleOutcome> =>
  Promise.resolve({ taskId: i.taskId, success: true, error: null, conflicts: [] })

describe('overlayReschedules / pendingTaskIds (rein)', () => {
  it('legt Slot + Techniker + Status über die betroffene Aufgabe', () => {
    const entries: TaskRescheduleEntry[] = [
      { taskId: 't1', technicianId: 'tech-9', start: 'S', end: 'E', ts: 1 },
    ]
    const [t] = overlayReschedules([task()], entries)
    expect(t).toMatchObject({ technicianId: 'tech-9', scheduledStart: 'S', scheduledEnd: 'E', status: 'scheduled' })
    expect(pendingTaskIds(entries).has('t1')).toBe(true)
  })
  it('lässt unbeteiligte Aufgaben unverändert', () => {
    const [t] = overlayReschedules([task({ id: 't2' })], [{ taskId: 't1', technicianId: 'x', start: 'S', end: 'E', ts: 1 }])
    expect(t.scheduledStart).toBeNull()
  })
})

describe('createOfflineTasks (Outbox + Sync, ADR-0033)', () => {
  it('offline queued + optimistisch, Reconnect spielt es an den Server', async () => {
    let calls = 0
    const { base, setOffline } = makeBase((i) => { calls++; return ok(i) })
    const off = createOfflineTasks(base, new MemoryStore())

    setOffline(true)
    const outcome = await off.reschedule(item())
    expect(outcome.success).toBe(true)              // optimistisch
    expect(calls).toBe(0)                            // nichts am Server
    expect(off.getStatus().pending).toBe(1)          // in der Outbox
    expect((await off.pendingIds()).has('t1')).toBe(true)
    // Overlay zeigt die ausstehende Umterminierung.
    const [t] = await off.overlay([task()])
    expect(t).toMatchObject({ technicianId: 'tech-1', status: 'scheduled' })

    setOffline(false)
    await off.flush()
    expect(calls).toBe(1)                            // beim Reconnect gesendet
    expect(off.getStatus().pending).toBe(0)          // Outbox leer
    expect(off.getStatus().error).toBeNull()
  })

  it('mehrfaches Umterminieren VOR dem Sync ist LWW (nur der letzte Stand)', async () => {
    const seen: string[] = []
    const { base, setOffline } = makeBase((i) => { seen.push(i.start); return ok(i) })
    const off = createOfflineTasks(base, new MemoryStore())
    setOffline(true)
    await off.reschedule(item({ start: '2026-07-20T08:00:00Z', end: '2026-07-20T09:00:00Z' }))
    await off.reschedule(item({ start: '2026-07-20T10:00:00Z', end: '2026-07-20T11:00:00Z' }))
    expect(off.getStatus().pending).toBe(1)          // ein Schlüssel je Aufgabe
    setOffline(false)
    await off.flush()
    expect(seen).toEqual(['2026-07-20T10:00:00Z'])   // nur der letzte Stand reist
  })

  it('Konflikt beim Sync: Outbox geleert + Nachlauf im Status gemeldet', async () => {
    const conflict = (i: BulkScheduleItem): Promise<BulkScheduleOutcome> =>
      Promise.resolve({ taskId: i.taskId, success: false, error: 'Terminkonflikt beim Techniker.', conflicts: [] })
    const { base, setOffline } = makeBase(conflict)
    const off = createOfflineTasks(base, new MemoryStore())
    setOffline(true)
    await off.reschedule(item())
    setOffline(false)
    await off.flush()
    expect(off.getStatus().pending).toBe(0)          // Eintrag ist „durch"
    expect(off.getStatus().error).toContain('Terminkonflikt')
  })
})
