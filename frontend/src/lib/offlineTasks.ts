// ADR-0033 (Umterminieren offline) + ADR-0040 (Batch-Terminieren offline) +
// ADR-0044 (Zuweisen offline) — Task-Mutationen im Funkloch. Ein Dispatcher kann eine
// Aufgabe umterminieren, (batch-)terminieren ODER einem Techniker zuweisen; der Vorgang
// landet in EINER Task-Outbox und wird beim nächsten Netz nachgeholt.
//
// Besonderheiten:
//  * ZWEI kinds je Aufgabe: 'reschedule' (Slot + Techniker + Status→scheduled) und
//    'assign' (nur Techniker, Status bleibt). EIN Schlüssel je Aufgabe ⇒ LWW: die
//    letzte Aktion VOR dem Sync gewinnt (auch über die kinds hinweg — wer erst zuweist
//    und dann terminiert, sendet nur die Terminierung, und umgekehrt).
//  * KONFLIKT-NACHLAUF: der Server kann eine Umterminierung beim Sync ablehnen
//    (Terminkonflikt beim Techniker, DB-Netz 017). Anders als online (Sofort-Report)
//    erfährt der Nutzer das erst beim Sync; der Eintrag wird verworfen und gemeldet.
import { ApiError } from '../api/http/client'
import type {
  BulkItemOutcome, BulkScheduleItem, BulkScheduleOutcome, MaintenanceTask, TasksApi,
} from '../api/types'
import { createKvStore, type KvStore } from './idb'
import type { SyncStatus } from './offlineProtocol'

const OUTBOX = 'taskOutbox'

export interface TaskOutboxEntry {
  kind: 'reschedule' | 'assign'
  taskId: string
  technicianId: string
  start?: string   // nur bei 'reschedule'
  end?: string     // nur bei 'reschedule'
  ts: number
}

// EIN Schlüssel je Aufgabe (kind-übergreifend) ⇒ LWW. Prefix historisch belassen
// ('reschedule:'), damit vorhandene Offline-Einträge nach dem Update nicht verwaisen.
export const taskKey = (taskId: string) => `reschedule:${taskId}`

export function isNetworkError(err: unknown): boolean {
  return err instanceof ApiError && err.status === 0
}

/** Ausstehende Task-Mutationen über die (gecachte) Aufgabenliste legen — spiegelt die
 *  Server-Semantik (BulkAssignService/BulkScheduler): 'reschedule' setzt Slot + Techniker
 *  + Status 'scheduled'; 'assign' setzt Techniker (ohne Slot) und hebt due/postponed nach
 *  'scheduled' (scheduled bleibt scheduled). Rein (unit-getestet), damit die Offline-Sicht
 *  genau das zeigt, was der Sync später herstellt. */
export function overlayTaskOutbox(
  tasks: MaintenanceTask[], entries: TaskOutboxEntry[],
): MaintenanceTask[] {
  const byTask = new Map(entries.map((e) => [e.taskId, e]))
  return tasks.map((t) => {
    const e = byTask.get(t.id)
    if (!e) return t
    if (e.kind === 'reschedule')
      return { ...t, technicianId: e.technicianId, scheduledStart: e.start!, scheduledEnd: e.end!, status: 'scheduled' }
    // assign: due/postponed → scheduled (ohne Slot), scheduled bleibt.
    const status = t.status === 'due' || t.status === 'postponed' ? 'scheduled' : t.status
    return { ...t, technicianId: e.technicianId, status }
  })
}

export const pendingTaskIds = (entries: TaskOutboxEntry[]): Set<string> =>
  new Set(entries.map((e) => e.taskId))

export interface OfflineTasks {
  /** Online: echter Endpoint (mit Konflikt-Report). Offline: in die Outbox + optimistisch. */
  reschedule(item: BulkScheduleItem): Promise<BulkScheduleOutcome>
  /** Sammel-Terminierung (ADR-0040). Online: ein bulk-schedule-Aufruf (atomarer Konflikt-
   *  Report). Offline: jede Position wandert einzeln in die Task-Outbox; der Sync spielt
   *  sie Position für Position nach. */
  bulkSchedule(items: BulkScheduleItem[]): Promise<BulkScheduleOutcome[]>
  /** Sammel-Zuweisung (ADR-0044). Online: ein bulk-assign-Aufruf. Offline: je Aufgabe ein
   *  'assign'-Eintrag in die Task-Outbox; der Sync spielt jede Zuweisung einzeln nach. */
  bulkAssign(taskIds: string[], technicianId: string): Promise<BulkItemOutcome[]>
  /** Ausstehende Task-Mutationen über eine Aufgabenliste legen (optimistische Sicht). */
  overlay(tasks: MaintenanceTask[]): Promise<MaintenanceTask[]>
  /** Ids der Aufgaben mit ausstehender Mutation (für die „wird synchronisiert"-Markierung). */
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

  const outboxAll = () => store.all<TaskOutboxEntry>(OUTBOX)
  const refreshPending = async () => set({ pending: (await outboxAll()).length })

  // Spielt EINEN Outbox-Eintrag am Server nach; wirft weiter, wenn es ein Netzfehler ist.
  // Rückgabe: fachliche Fehlermeldung (Konflikt/Ablehnung) oder null bei Erfolg.
  async function replay(e: TaskOutboxEntry): Promise<string | null> {
    if (e.kind === 'reschedule') {
      const outcome = await base.reschedule({
        taskId: e.taskId, technicianId: e.technicianId, start: e.start!, end: e.end!,
      })
      return outcome.success ? null : `Umterminierung beim Sync abgelehnt (${outcome.error ?? 'Terminkonflikt'}).`
    }
    const [outcome] = await base.bulkAssign([e.taskId], e.technicianId)
    return outcome?.success ? null : `Zuweisung beim Sync abgelehnt (${outcome?.error ?? 'unbekannt'}).`
  }

  async function doFlush(): Promise<void> {
    const entries = (await outboxAll()).sort((a, b) => a.ts - b.ts)
    for (const e of entries) {
      try {
        const rejection = await replay(e)
        // Erfolg ODER fachliche Ablehnung sind beide „durch" — der Eintrag verlässt die
        // Outbox; eine Ablehnung wird als Nachlauf gemeldet.
        await store.delete(OUTBOX, taskKey(e.taskId))
        if (rejection) set({ error: rejection })
      } catch (err) {
        if (isNetworkError(err)) { set({ online: false }); await refreshPending(); return }
        // 404/422 o. Ä.: nie erfolgreich ⇒ Eintrag raus + melden.
        await store.delete(OUTBOX, taskKey(e.taskId))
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

  async function enqueue(e: TaskOutboxEntry): Promise<void> {
    set({ online: false })
    await store.set(OUTBOX, taskKey(e.taskId), e)
    await refreshPending()
    void flush()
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
        await enqueue({ kind: 'reschedule', ...item, ts: Date.now() })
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
        for (const it of items)
          await store.set(OUTBOX, taskKey(it.taskId), { kind: 'reschedule', ...it, ts: Date.now() })
        await refreshPending()
        void flush()
        return items.map((it) => ({ taskId: it.taskId, success: true, error: null, conflicts: [] }))
      }
    },

    async bulkAssign(taskIds, technicianId) {
      try {
        const outcomes = await base.bulkAssign(taskIds, technicianId)
        set({ online: true })
        return outcomes
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
        for (const taskId of taskIds)
          await store.set(OUTBOX, taskKey(taskId), { kind: 'assign', taskId, technicianId, ts: Date.now() })
        await refreshPending()
        void flush()
        return taskIds.map((taskId) => ({ taskId, success: true, error: null }))
      }
    },

    async overlay(tasks) {
      return overlayTaskOutbox(tasks, await outboxAll())
    },

    async pendingIds() {
      return pendingTaskIds(await outboxAll())
    },
  }
}
