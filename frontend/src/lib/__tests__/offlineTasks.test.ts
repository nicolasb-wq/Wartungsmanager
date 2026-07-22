// @vitest-environment node
import { describe, expect, it } from 'vitest'
import {
  createOfflineTasks, overlayTaskOutbox, pendingTaskIds, type TaskOutboxEntry,
} from '../offlineTasks'
import { ApiError } from '../../api/http/client'
import { MemoryStore } from '../idb'
import type {
  BulkItemOutcome, BulkScheduleItem, BulkScheduleOutcome, MaintenanceTask, TasksApi,
} from '../../api/types'

const task = (over: Partial<MaintenanceTask> = {}): MaintenanceTask => ({
  id: 't1', assetLabel: 'Therme', customerName: 'K', postalCode: '20095', city: 'HH',
  status: 'due', dueFrom: '2026-07-01', dueUntil: '2026-07-31',
  technicianId: null, scheduledStart: null, scheduledEnd: null, ...over,
})

const item = (over: Partial<BulkScheduleItem> = {}): BulkScheduleItem => ({
  taskId: 't1', technicianId: 'tech-1',
  start: '2026-07-20T08:00:00Z', end: '2026-07-20T09:00:00Z', ...over,
})

// „Server" = frei steuerbares reschedule/bulkSchedule/bulkAssign + Netz-Schalter (offline ⇒ ApiError(0)).
function makeBase(
  impl: (i: BulkScheduleItem) => Promise<BulkScheduleOutcome>,
  assignImpl?: (ids: string[], tech: string) => Promise<BulkItemOutcome[]>,
) {
  let offline = false
  const base = {
    reschedule: (i: BulkScheduleItem) =>
      offline ? Promise.reject(new ApiError(0, 'net')) : impl(i),
    bulkSchedule: (items: BulkScheduleItem[]) =>
      offline ? Promise.reject(new ApiError(0, 'net')) : Promise.all(items.map(impl)),
    bulkAssign: (ids: string[], tech: string) =>
      offline ? Promise.reject(new ApiError(0, 'net'))
        : (assignImpl?.(ids, tech)
          ?? Promise.resolve(ids.map((taskId) => ({ taskId, success: true, error: null })))),
  } as unknown as TasksApi
  return { base, setOffline: (v: boolean) => { offline = v } }
}
const ok = (i: BulkScheduleItem): Promise<BulkScheduleOutcome> =>
  Promise.resolve({ taskId: i.taskId, success: true, error: null, conflicts: [] })

describe('overlayTaskOutbox / pendingTaskIds (rein)', () => {
  it('reschedule: legt Slot + Techniker + Status über die betroffene Aufgabe', () => {
    const entries: TaskOutboxEntry[] = [
      { kind: 'reschedule', taskId: 't1', technicianId: 'tech-9', start: 'S', end: 'E', ts: 1 },
    ]
    const [t] = overlayTaskOutbox([task()], entries)
    expect(t).toMatchObject({ technicianId: 'tech-9', scheduledStart: 'S', scheduledEnd: 'E', status: 'scheduled' })
    expect(pendingTaskIds(entries).has('t1')).toBe(true)
  })
  it('assign: setzt Techniker + hebt due→scheduled (ohne Slot), wie der Server', () => {
    const [t] = overlayTaskOutbox([task()],   // task() ist 'due'
      [{ kind: 'assign', taskId: 't1', technicianId: 'tech-9', ts: 1 }])
    expect(t).toMatchObject({ technicianId: 'tech-9', status: 'scheduled' })
    expect(t.scheduledStart).toBeNull()       // Zuweisung ohne Slot
  })
  it('lässt unbeteiligte Aufgaben unverändert', () => {
    const [t] = overlayTaskOutbox([task({ id: 't2' })],
      [{ kind: 'reschedule', taskId: 't1', technicianId: 'x', start: 'S', end: 'E', ts: 1 }])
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

  it('bulkSchedule offline: alle Positionen in die Outbox + optimistisch, Reconnect spielt jede nach (ADR-0040)', async () => {
    const seen: string[] = []
    const { base, setOffline } = makeBase((i) => { seen.push(i.taskId); return ok(i) })
    const off = createOfflineTasks(base, new MemoryStore())

    setOffline(true)
    const outcomes = await off.bulkSchedule([
      item({ taskId: 't1' }), item({ taskId: 't2' }), item({ taskId: 't3' }),
    ])
    expect(outcomes.map((o) => o.success)).toEqual([true, true, true])   // optimistisch
    expect(seen).toEqual([])                                              // nichts am Server
    expect(off.getStatus().pending).toBe(3)                              // je Aufgabe ein Schlüssel
    // Overlay zeigt alle drei als terminiert.
    const overlaid = await off.overlay([task({ id: 't1' }), task({ id: 't2' }), task({ id: 't3' })])
    expect(overlaid.every((t) => t.status === 'scheduled')).toBe(true)

    setOffline(false)
    await off.flush()
    expect(seen.sort()).toEqual(['t1', 't2', 't3'])                       // jede Position nachgespielt
    expect(off.getStatus().pending).toBe(0)
    expect(off.getStatus().error).toBeNull()
  })

  it('bulkSchedule online: reicht direkt an den Server durch (kein Outbox-Umweg)', async () => {
    const seen: string[] = []
    const { base } = makeBase((i) => { seen.push(i.taskId); return ok(i) })
    const off = createOfflineTasks(base, new MemoryStore())
    const outcomes = await off.bulkSchedule([item({ taskId: 't1' }), item({ taskId: 't2' })])
    expect(outcomes.map((o) => o.taskId)).toEqual(['t1', 't2'])
    expect(seen).toEqual(['t1', 't2'])                                    // sofort am Server
    expect(off.getStatus().pending).toBe(0)                              // nichts in der Outbox
  })

  it('bulkAssign offline: Zuweisungen in die Outbox (nur Techniker), Reconnect spielt sie nach (ADR-0044)', async () => {
    const assigned: Array<[string[], string]> = []
    const { base, setOffline } = makeBase(ok, (ids, tech) => {
      assigned.push([ids, tech]); return Promise.resolve(ids.map((taskId) => ({ taskId, success: true, error: null })))
    })
    const off = createOfflineTasks(base, new MemoryStore())

    setOffline(true)
    const outcomes = await off.bulkAssign(['t1', 't2'], 'tech-7')
    expect(outcomes.map((o) => o.success)).toEqual([true, true])   // optimistisch
    expect(assigned).toEqual([])                                    // nichts am Server
    expect(off.getStatus().pending).toBe(2)
    // Overlay spiegelt den Server: due → scheduled (Techniker gesetzt, KEIN Slot).
    const [t] = await off.overlay([task({ id: 't1' })])
    expect(t).toMatchObject({ technicianId: 'tech-7', status: 'scheduled' })
    expect(t.scheduledStart).toBeNull()

    setOffline(false)
    await off.flush()
    expect(assigned.map(([ids]) => ids).flat().sort()).toEqual(['t1', 't2'])   // je Aufgabe nachgespielt
    expect(off.getStatus().pending).toBe(0)
    expect(off.getStatus().error).toBeNull()
  })

  it('LWW über kinds: erst zuweisen, dann terminieren VOR dem Sync ⇒ nur die Terminierung reist', async () => {
    const scheduled: string[] = []
    const assigned: string[] = []
    const { base, setOffline } = makeBase(
      (i) => { scheduled.push(i.taskId); return ok(i) },
      (ids, _t) => { assigned.push(...ids); return Promise.resolve(ids.map((taskId) => ({ taskId, success: true, error: null }))) },
    )
    const off = createOfflineTasks(base, new MemoryStore())
    setOffline(true)
    await off.bulkAssign(['t1'], 'tech-1')                 // zuerst zuweisen
    await off.reschedule(item({ taskId: 't1' }))           // dann terminieren (überschreibt, gleicher Schlüssel)
    expect(off.getStatus().pending).toBe(1)                // EIN Eintrag je Aufgabe
    setOffline(false)
    await off.flush()
    expect(scheduled).toEqual(['t1'])                      // nur die letzte Aktion reist …
    expect(assigned).toEqual([])                           // … die Zuweisung nicht
  })

  it('bulkAssign online: reicht direkt an den Server durch (kein Outbox-Umweg)', async () => {
    const assigned: string[] = []
    const { base } = makeBase(ok, (ids, _t) => {
      assigned.push(...ids); return Promise.resolve(ids.map((taskId) => ({ taskId, success: true, error: null })))
    })
    const off = createOfflineTasks(base, new MemoryStore())
    const outcomes = await off.bulkAssign(['t1', 't2'], 'tech-1')
    expect(outcomes.map((o) => o.taskId)).toEqual(['t1', 't2'])
    expect(assigned).toEqual(['t1', 't2'])
    expect(off.getStatus().pending).toBe(0)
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
