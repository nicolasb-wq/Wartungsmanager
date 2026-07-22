// ADR-0033 (Umterminieren offline-fähig) — hebt die Online-only-Grenze aus ADR-0026
// auf. Ein Dispatcher im Funkloch kann eine Aufgabe umterminieren; der Vorgang
// landet in einer SEPARATEN Task-Outbox und wird beim nächsten Netz nachgeholt.
//
// Besonderheiten gegenüber den anderen Outboxen:
//  * Genau EIN kind: 'reschedule' (Slot + Techniker je Aufgabe). LWW auf demselben
//    Schlüssel — mehrfaches Umterminieren VOR dem Sync behält nur den letzten Stand.
//  * KONFLIKT-NACHLAUF: der Server kann die Umterminierung beim Sync ablehnen
//    (Terminkonflikt beim Techniker — das DB-Netz aus Migration 017). Anders als
//    online (sofortiger Konflikt-Report) erfährt der Nutzer das erst beim Sync;
//    der Eintrag wird verworfen und der Konflikt in den Sync-Status gemeldet.
import { ApiError } from '../api/http/client'
import type { BulkScheduleItem, BulkScheduleOutcome, MaintenanceTask, TasksApi } from '../api/types'
import { createKvStore, type KvStore } from './idb'
import type { SyncStatus } from './offlineProtocol'

const OUTBOX = 'taskOutbox'

export interface TaskRescheduleEntry {
  taskId: string
  technicianId: string
  start: string
  end: string
  ts: number
}

export const rescheduleKey = (taskId: string) => `reschedule:${taskId}`

export function isNetworkError(err: unknown): boolean {
  return err instanceof ApiError && err.status === 0
}

/** Ausstehende Umterminierungen über die (gecachte) Aufgabenliste legen: setzt je
 *  betroffener Aufgabe Slot + Techniker + Status 'scheduled'. Rein (unit-getestet),
 *  damit die Offline-Sicht die eigene Umterminierung sofort zeigt. */
export function overlayReschedules(
  tasks: MaintenanceTask[], entries: TaskRescheduleEntry[],
): MaintenanceTask[] {
  const byTask = new Map(entries.map((e) => [e.taskId, e]))
  return tasks.map((t) => {
    const e = byTask.get(t.id)
    return e
      ? { ...t, technicianId: e.technicianId, scheduledStart: e.start, scheduledEnd: e.end, status: 'scheduled' }
      : t
  })
}

export const pendingTaskIds = (entries: TaskRescheduleEntry[]): Set<string> =>
  new Set(entries.map((e) => e.taskId))

export interface OfflineTasks {
  /** Online: echter Endpoint (mit Konflikt-Report). Offline: in die Outbox + optimistisch. */
  reschedule(item: BulkScheduleItem): Promise<BulkScheduleOutcome>
  /** Sammel-Terminierung (ADR-0040). Online: ein bulk-schedule-Aufruf (atomarer Konflikt-
   *  Report). Offline: jede Position wandert einzeln in DIESELBE Task-Outbox wie das
   *  Umterminieren; der Sync spielt sie Position für Position nach. */
  bulkSchedule(items: BulkScheduleItem[]): Promise<BulkScheduleOutcome[]>
  /** Ausstehende Umterminierungen über eine Aufgabenliste legen (optimistische Sicht). */
  overlay(tasks: MaintenanceTask[]): Promise<MaintenanceTask[]>
  /** Ids der Aufgaben mit ausstehender Umterminierung (für die „wird synchronisiert"-Markierung). */
  pendingIds(): Promise<Set<string>>
  flush(): Promise<void>
  subscribe(listener: (s: SyncStatus) => void): () => void
  getStatus(): SyncStatus
}

export function createOfflineTasks(base: TasksApi, store: KvStore = createKvStore()): OfflineTasks {
  const listeners = new Set<(s: SyncStatus) => void>()
  let status: SyncStatus = {
    online: typeof navigator === 'undefined' ? true : navigator.onLine,
    pending: 0, error: null,
  }
  const emit = () => listeners.forEach((l) => l(status))
  const set = (p: Partial<SyncStatus>) => { status = { ...status, ...p }; emit() }

  const outboxAll = () => store.all<TaskRescheduleEntry>(OUTBOX)
  const refreshPending = async () => set({ pending: (await outboxAll()).length })

  async function doFlush(): Promise<void> {
    const entries = (await outboxAll()).sort((a, b) => a.ts - b.ts)
    for (const e of entries) {
      try {
        const outcome = await base.reschedule({
          taskId: e.taskId, technicianId: e.technicianId, start: e.start, end: e.end,
        })
        // Erfolg ODER fachliche Ablehnung (Konflikt) sind beide „durch" — der Eintrag
        // verlässt die Outbox; ein Konflikt wird als Nachlauf gemeldet.
        await store.delete(OUTBOX, rescheduleKey(e.taskId))
        if (!outcome.success)
          set({ error: `Umterminierung beim Sync abgelehnt (${outcome.error ?? 'Terminkonflikt'}).` })
      } catch (err) {
        if (isNetworkError(err)) { set({ online: false }); await refreshPending(); return }
        // 404/422 o. Ä.: nie erfolgreich ⇒ Eintrag raus + melden.
        await store.delete(OUTBOX, rescheduleKey(e.taskId))
        set({ error: err instanceof ApiError ? err.message : 'Synchronisierung fehlgeschlagen.' })
      }
    }
    set({ online: true })
    await refreshPending()
  }

  // Flushes serialisieren (Kette), nie überlappen — wie bei Protokollen/Anlagen.
  let chain: Promise<void> = Promise.resolve()
  function flush(): Promise<void> {
    chain = chain.then(doFlush, doFlush)
    return chain
  }

  return {
    subscribe(l) { listeners.add(l); l(status); return () => { listeners.delete(l) } },
    getStatus: () => status,
    flush,

    async reschedule(item) {
      try {
        const outcome = await base.reschedule(item)
        set({ online: true })
        return outcome
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
        await store.set(OUTBOX, rescheduleKey(item.taskId), { ...item, ts: Date.now() })
        await refreshPending()
        void flush()
        // Optimistisch: als „erfolgreich" behandeln — der echte Konflikt (falls einer
        // entsteht) kommt beim Sync als Nachlauf. Kein Konflikt-Report offline möglich.
        return { taskId: item.taskId, success: true, error: null, conflicts: [] }
      }
    },

    async bulkSchedule(items) {
      try {
        const outcomes = await base.bulkSchedule(items)
        set({ online: true })
        return outcomes
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
        // Jede Position in DIESELBE Outbox wie das Umterminieren (ein Schlüssel je
        // Aufgabe). Der Sync spielt sie einzeln nach; kollidieren zwei Positionen des
        // Batches, meldet der Server-Nachlauf den Konflikt (kein Sofort-Report offline).
        for (const it of items)
          await store.set(OUTBOX, rescheduleKey(it.taskId), { ...it, ts: Date.now() })
        await refreshPending()
        void flush()
        return items.map((it) => ({ taskId: it.taskId, success: true, error: null, conflicts: [] }))
      }
    },

    async overlay(tasks) {
      return overlayReschedules(tasks, await outboxAll())
    },

    async pendingIds() {
      return pendingTaskIds(await outboxAll())
    },
  }
}
