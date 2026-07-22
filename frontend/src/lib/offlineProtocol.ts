// Stufe-1.3 (Offline-Erfassung) — der Kern gegen Datenverlust im Funkloch.
//
// Prinzip: JEDE Protokoll-Änderung wird ZUERST lokal (IndexedDB) festgeschrieben
// und in eine Outbox gelegt; der Server-Schreibvorgang folgt best-effort und wird
// bei Verbindung nachgeholt. Fällt das Netz mitten in der Erfassung aus (oder wird
// die App geschlossen), überlebt die Arbeit in der Outbox und synchronisiert beim
// nächsten Netz. patchItem ist zustandssetzend ⇒ Wiederholung ist idempotent.
//
// Bewusst NUR für den bereits (online) GESTARTETEN Entwurf: Offline-Start braucht
// Offline-Checklisten (späteres Inkrement). Konflikt: Der Server friert beim
// Abschluss ein (ADR-0009) und antwortet auf spätere Schreibversuche mit 409 —
// das ist die Konflikt-Autorität; die Outbox verwirft solche Einträge und meldet.
import { ApiError } from '../api/http/client'
import type { ChecklistItemTemplate, ItemPatchInput, Protocol, ProtocolItem, ProtocolsApi } from '../api/types'
import { createKvStore, type KvStore } from './idb'

export type ItemPatch = ItemPatchInput
export type CompleteInput = { signerName: string | null; customerAbsent: boolean; signatureDataUrl: string | null }

export type OutboxEntry =
  | { kind: 'patch'; protocolId: string; itemId: string; patch: ItemPatch; ts: number }
  | { kind: 'complete'; protocolId: string; abschluss: CompleteInput; ts: number }
  // Offline-Start: ein lokal gemintetes Protokoll (Client-Id), das der Server beim
  // Sync unter derselben Id adoptiert. Muss VOR den zugehörigen Patches syncen.
  | { kind: 'start'; protocolId: string; taskId: string; ts: number }
  // Offline-Mangelfoto (ADR-0022): der Blob liegt separat im 'photos'-Store unter
  // `${protocolId}:${itemId}`; dieser Eintrag markiert den ausstehenden Upload.
  | { kind: 'photo'; protocolId: string; itemId: string; ts: number }

/** Fehlt die Checkliste im Cache (nie online geöffnet), kann offline kein Gerüst
 *  gebaut werden — der Aufrufer zeigt dann einen klaren Hinweis. */
export class OfflineChecklistMissingError extends Error {
  constructor() { super('Checkliste ist offline nicht verfügbar — die Aufgabe einmal online öffnen.') }
}

export interface SyncStatus {
  online: boolean
  /** Anzahl noch nicht synchronisierter Änderungen (alle Protokolle). */
  pending: number
  /** Konflikt-/Fehlertext (z. B. „bereits abgeschlossen"), sonst null. */
  error: string | null
}

// ---- Reine Helfer (unit-getestet) ----------------------------------------

export function outboxKey(e: { kind: string; protocolId: string; itemId?: string }): string {
  // patch je (Protokoll, Punkt): erneutes Bearbeiten VOR dem Sync überschreibt
  // denselben Schlüssel ⇒ nur der letzte Wert reist (lokales Last-Write-Wins).
  if (e.kind === 'patch') return `patch:${e.protocolId}:${e.itemId}`
  if (e.kind === 'photo') return `photo:${e.protocolId}:${e.itemId}`
  if (e.kind === 'start') return `start:${e.protocolId}`
  return `complete:${e.protocolId}`
}

/** Ablage-Schlüssel des Foto-Blobs im 'photos'-Store. */
function photoBlobKey(protocolId: string, itemId: string): string {
  return `${protocolId}:${itemId}`
}

export function applyPatch(p: Protocol, itemId: string, patch: ItemPatch): Protocol {
  return {
    ...p,
    items: p.items.map((it) => {
      if (it.id !== itemId) return it
      const { defect, ...rest } = patch
      const next: ProtocolItem = { ...it, ...rest }
      // Mangel-Entwurf trägt kein Foto (das reist separat) — hasPhoto/Alt-Data-URL
      // vom bisherigen Stand übernehmen, sonst würde die Foto-Sicht lokal verschwinden.
      if ('defect' in patch)
        next.defect = defect
          ? { ...defect, photoDataUrl: it.defect?.photoDataUrl ?? null, hasPhoto: it.defect?.hasPhoto ?? false }
          : null
      return next
    }),
  }
}

/** Ausstehende Outbox-Patches dieses Protokolls über den Server-/Lokalstand legen. */
export function mergePending(p: Protocol, entries: OutboxEntry[]): Protocol {
  const patches = entries
    .filter((e): e is Extract<OutboxEntry, { kind: 'patch' }> => e.kind === 'patch' && e.protocolId === p.id)
    .sort((a, b) => a.ts - b.ts)
  return patches.reduce((acc, e) => applyPatch(acc, e.itemId, e.patch), p)
}

export function isNetworkError(err: unknown): boolean {
  return err instanceof ApiError && err.status === 0
}

function conflictMessage(err: unknown): string {
  if (err instanceof ApiError && err.status === 409)
    return 'Protokoll wurde bereits abgeschlossen — spätere Änderung nicht übernommen.'
  if (err instanceof ApiError && err.status === 404)
    return 'Protokoll nicht mehr gefunden — Änderung konnte nicht gespeichert werden.'
  return err instanceof ApiError ? err.message : 'Synchronisierung fehlgeschlagen.'
}

// ---- Der Offline-Dekorator ------------------------------------------------

export interface OfflineProtocols {
  get(protocolId: string): Promise<Protocol | null>
  /** Startet (oder setzt fort) das Protokoll einer Aufgabe. Online: echter Server-
   *  Start/Resume. Offline: baut aus der (gecachten) Vorlage ein lokales Protokoll
   *  und queued den Start — der Server adoptiert es beim Sync unter derselben Id. */
  startOrResume(taskId: string, checklist: ChecklistItemTemplate[]): Promise<Protocol>
  patchItem(protocolId: string, itemId: string, patch: ItemPatch): Promise<ProtocolItem>
  /** ADR-0022: Mangelfoto binär hochladen (online) — Offline-Queue folgt (Layer 3). */
  uploadPhoto(protocolId: string, itemId: string, photo: Blob): Promise<void>
  /** Mangelfoto laden (online); null ⇒ keins. */
  getPhoto(protocolId: string, itemId: string): Promise<Blob | null>
  complete(protocolId: string, abschluss: CompleteInput): Promise<Protocol>
  downloadPdf(protocolId: string): Promise<Blob>
  hasPendingComplete(protocolId: string): Promise<boolean>
  flush(): Promise<void>
  subscribe(listener: (s: SyncStatus) => void): () => void
  getStatus(): SyncStatus
}

export function createOfflineProtocols(base: ProtocolsApi, store: KvStore = createKvStore()): OfflineProtocols {
  const listeners = new Set<(s: SyncStatus) => void>()
  let status: SyncStatus = {
    online: typeof navigator === 'undefined' ? true : navigator.onLine,
    pending: 0, error: null,
  }
  const emit = () => listeners.forEach((l) => l(status))
  const set = (p: Partial<SyncStatus>) => { status = { ...status, ...p }; emit() }

  const outboxAll = () => store.all<OutboxEntry>('outbox')
  const pendingFor = async (id: string) => (await outboxAll()).filter((e) => e.protocolId === id)
  const refreshPending = async () => set({ pending: (await outboxAll()).length })

  // Beim Start-Sync vergibt der Server EIGENE Item-Ids. Die offline erfassten
  // Patches tragen aber die LOKALEN Item-Ids ⇒ sie werden hier von der (stabilen)
  // Position auf die echten Server-Item-Ids umgeschlüsselt, sonst liefen sie ins
  // 404-Leere. Läuft VOR dem Patch-Pass, damit dieser die neuen Schlüssel sieht.
  async function remapItemEntries(protocolId: string, real: Protocol): Promise<void> {
    const localP = await store.get<Protocol>('protocols', protocolId)
    if (!localP) return
    const posByLocalItem = new Map(localP.items.map((it) => [it.id, it.position]))
    const serverItemByPos = new Map(real.items.map((it) => [it.position, it.id]))
    const itemEntries = (await outboxAll()).filter(
      (e): e is Extract<OutboxEntry, { kind: 'patch' } | { kind: 'photo' }> =>
        (e.kind === 'patch' || e.kind === 'photo') && e.protocolId === protocolId,
    )
    for (const e of itemEntries) {
      const pos = posByLocalItem.get(e.itemId)
      const serverItemId = pos === undefined ? undefined : serverItemByPos.get(pos)
      if (!serverItemId || serverItemId === e.itemId) continue
      // Foto-Blob liegt unter der LOKALEN Item-Id — auf die Server-Id umziehen.
      if (e.kind === 'photo') {
        const blob = await store.get<Blob>('photos', photoBlobKey(protocolId, e.itemId))
        if (blob) {
          await store.set('photos', photoBlobKey(protocolId, serverItemId), blob)
          await store.delete('photos', photoBlobKey(protocolId, e.itemId))
        }
      }
      await store.delete('outbox', outboxKey(e))
      const moved: OutboxEntry = { ...e, itemId: serverItemId }
      await store.set('outbox', outboxKey(moved), moved)
    }
  }

  async function doFlush(): Promise<void> {
    // Pass 1: STARTS zuerst — Server adoptiert die Client-Id, liefert echte Item-
    // Ids; danach die Patches darauf umschlüsseln (remapPatches).
    const starts = (await outboxAll())
      .filter((e): e is Extract<OutboxEntry, { kind: 'start' }> => e.kind === 'start')
      .sort((a, b) => a.ts - b.ts)
    for (const e of starts) {
      try {
        const real = await base.start(e.taskId, e.protocolId)   // idempotent (Client-Id = Id)
        await remapItemEntries(e.protocolId, real)
        await store.set('protocols', real.id, real)
        await store.delete('outbox', outboxKey(e))
      } catch (err) {
        if (isNetworkError(err)) { set({ online: false }); await refreshPending(); return }
        await store.delete('outbox', outboxKey(e))   // z. B. Aufgabe weg: nie erfolgreich
        set({ error: conflictMessage(err) })
      }
    }

    // Pass 2: Patches + Abschlüsse (jetzt auf echte Item-Ids gemappt), ts-geordnet.
    const rest = (await outboxAll()).filter((e) => e.kind !== 'start').sort((a, b) => a.ts - b.ts)
    for (const e of rest) {
      try {
        if (e.kind === 'patch') {
          await base.patchItem(e.protocolId, e.itemId, e.patch)
        } else if (e.kind === 'photo') {
          const blob = await store.get<Blob>('photos', photoBlobKey(e.protocolId, e.itemId))
          if (blob) await base.uploadPhoto(e.protocolId, e.itemId, blob)
          await store.delete('photos', photoBlobKey(e.protocolId, e.itemId))
        } else if (e.kind === 'complete') {
          const done = await base.complete(e.protocolId, e.abschluss)
          await store.set('protocols', done.id, done)   // echten Abschluss (Hash/Freeze) übernehmen
        }
        await store.delete('outbox', outboxKey(e))
      } catch (err) {
        if (isNetworkError(err)) { set({ online: false }); await refreshPending(); return }
        // Nicht-Netz (409 eingefroren / 404 weg): nie erfolgreich ⇒ raus, aber melden.
        if (e.kind === 'photo') await store.delete('photos', photoBlobKey(e.protocolId, e.itemId))
        await store.delete('outbox', outboxKey(e))
        set({ error: conflictMessage(err) })
      }
    }
    set({ online: true })
    await refreshPending()
  }

  // Flushes SERIALISIEREN (Kette) statt per Bool-Guard zu verwerfen: ein
  // awaitetes flush() läuft garantiert NACH einem bereits laufenden und sieht
  // den neuesten Stand — kein stilles No-op, keine überlappenden Server-Calls.
  let chain: Promise<void> = Promise.resolve()
  function flush(): Promise<void> {
    chain = chain.then(doFlush, doFlush)
    return chain
  }

  return {
    subscribe(l) { listeners.add(l); l(status); return () => { listeners.delete(l) } },
    getStatus: () => status,
    flush,
    downloadPdf: (id) => base.downloadPdf(id),

    // Foto immer ZUERST lokal (IndexedDB 'photos') + Outbox-Eintrag, Upload
    // best-effort/beim Sync — genau wie Patches. So überlebt ein im Funkloch
    // aufgenommenes Mangelfoto und lädt beim Reconnect hoch (mit Positions-
    // Reconciliation, falls das Protokoll offline gestartet wurde).
    async uploadPhoto(protocolId, itemId, photo) {
      await store.set('photos', photoBlobKey(protocolId, itemId), photo)
      const entry: OutboxEntry = { kind: 'photo', protocolId, itemId, ts: Date.now() }
      await store.set('outbox', outboxKey(entry), entry)
      await refreshPending()
      void flush()
    },

    async getPhoto(protocolId, itemId) {
      // Noch nicht hochgeladen ⇒ lokaler Blob; sonst vom Server (offline ⇒ null).
      const local = await store.get<Blob>('photos', photoBlobKey(protocolId, itemId))
      if (local) return local
      try { return await base.getPhoto(protocolId, itemId) }
      catch (err) { if (isNetworkError(err)) return null; throw err }
    },

    async hasPendingComplete(id) {
      return (await pendingFor(id)).some((e) => e.kind === 'complete')
    },

    async get(protocolId) {
      let p: Protocol | null = null
      let served = false
      try {
        p = await base.get(protocolId)
        if (p) { await store.set('protocols', p.id, p); set({ online: true }); served = true }
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
      }
      // Server hat's (noch) nicht: offline ODER lokal gestartet, dessen Start noch
      // nicht gesynct ist (base.get liefert dann null) ⇒ lokalen Stand nehmen.
      if (!served) p = (await store.get<Protocol>('protocols', protocolId)) ?? null
      if (!p) return null
      const merged = mergePending(p, await pendingFor(protocolId))
      await store.set('protocols', merged.id, merged)
      return merged
    },

    async startOrResume(taskId, checklist) {
      try {
        const draft = await base.findDraftByTask(taskId)
        if (draft) { await store.set('protocols', draft.id, draft); set({ online: true }); return draft }
        const started = await base.start(taskId, crypto.randomUUID())
        await store.set('protocols', started.id, started)
        set({ online: true })
        return started
      } catch (err) {
        if (!isNetworkError(err)) throw err
        // Offline: aus der gecachten Vorlage ein lokales Protokoll bauen + Start queuen.
        if (checklist.length === 0) throw new OfflineChecklistMissingError()
        set({ online: false })
        const protocolId = crypto.randomUUID()
        const local: Protocol = {
          id: protocolId, taskId, status: 'draft',
          items: checklist.map((c) => ({
            id: crypto.randomUUID(), position: c.position, label: c.label,
            itemType: c.itemType, unit: c.unit,
            result: null, measuredValue: null, note: null, defect: null,
          })),
          contentHash: null, signerName: null, customerAbsent: false, signatureDataUrl: null,
        }
        await store.set('protocols', protocolId, local)
        const entry: OutboxEntry = { kind: 'start', protocolId, taskId, ts: Date.now() }
        await store.set('outbox', outboxKey(entry), entry)
        await refreshPending()
        void flush()
        return local
      }
    },

    async patchItem(protocolId, itemId, patch) {
      const local = await store.get<Protocol>('protocols', protocolId)
      const merged = local ? applyPatch(local, itemId, patch) : null
      if (merged) await store.set('protocols', protocolId, merged)
      const entry: OutboxEntry = { kind: 'patch', protocolId, itemId, patch, ts: Date.now() }
      await store.set('outbox', outboxKey(entry), entry)
      await refreshPending()
      void flush()   // best-effort, nicht awaiten — UI bleibt flüssig
      // Optimistische Rückgabe aus dem gemergten Stand (trägt korrekt DefectView).
      const item = merged?.items.find((i) => i.id === itemId)
      return item ?? ({
        id: itemId, position: 0, label: '', itemType: 'check', unit: null,
        result: patch.result ?? null, measuredValue: patch.measuredValue ?? null, note: patch.note ?? null,
        defect: patch.defect ? { ...patch.defect, photoDataUrl: null, hasPhoto: false } : null,
      } satisfies ProtocolItem)
    },

    async complete(protocolId, abschluss) {
      const entry: OutboxEntry = { kind: 'complete', protocolId, abschluss, ts: Date.now() }
      await store.set('outbox', outboxKey(entry), entry)
      await refreshPending()
      try {
        const done = await base.complete(protocolId, abschluss)
        await store.set('protocols', done.id, done)
        await store.delete('outbox', outboxKey(entry))
        await refreshPending()
        return done
      } catch (err) {
        if (!isNetworkError(err)) { await store.delete('outbox', outboxKey(entry)); throw err }
        // Offline: Abschluss bleibt in der Outbox (Unterschrift/Name sicher);
        // der Aufrufer zeigt „Abschluss wartet auf Verbindung". Lokalen Stand zurück.
        set({ online: false })
        const localP = await store.get<Protocol>('protocols', protocolId)
        if (!localP) throw err
        return localP
      }
    },
  }
}
