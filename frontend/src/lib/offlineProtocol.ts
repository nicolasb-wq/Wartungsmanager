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
import type { Protocol, ProtocolItem, ProtocolsApi } from '../api/types'
import { createKvStore, type KvStore } from './idb'

export type ItemPatch = Partial<Pick<ProtocolItem, 'result' | 'measuredValue' | 'note' | 'defect'>>
export type CompleteInput = { signerName: string | null; customerAbsent: boolean; signatureDataUrl: string | null }

export type OutboxEntry =
  | { kind: 'patch'; protocolId: string; itemId: string; patch: ItemPatch; ts: number }
  | { kind: 'complete'; protocolId: string; abschluss: CompleteInput; ts: number }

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
  return e.kind === 'patch' ? `patch:${e.protocolId}:${e.itemId}` : `complete:${e.protocolId}`
}

export function applyPatch(p: Protocol, itemId: string, patch: ItemPatch): Protocol {
  return { ...p, items: p.items.map((it) => (it.id === itemId ? { ...it, ...patch } : it)) }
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
  patchItem(protocolId: string, itemId: string, patch: ItemPatch): Promise<ProtocolItem>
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

  async function doFlush(): Promise<void> {
    const all = (await outboxAll()).sort((a, b) => a.ts - b.ts)
    for (const e of all) {
      try {
        if (e.kind === 'patch') {
          await base.patchItem(e.protocolId, e.itemId, e.patch)
        } else {
          const done = await base.complete(e.protocolId, e.abschluss)
          await store.set('protocols', done.id, done)   // echten Abschluss (Hash/Freeze) übernehmen
        }
        await store.delete('outbox', outboxKey(e))
      } catch (err) {
        if (isNetworkError(err)) { set({ online: false }); await refreshPending(); return }
        // Nicht-Netz (409 eingefroren / 404 weg): nie erfolgreich ⇒ raus, aber melden.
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

    async hasPendingComplete(id) {
      return (await pendingFor(id)).some((e) => e.kind === 'complete')
    },

    async get(protocolId) {
      let p: Protocol | null = null
      try {
        p = await base.get(protocolId)
        if (p) { await store.set('protocols', p.id, p); set({ online: true }) }
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
        p = (await store.get<Protocol>('protocols', protocolId)) ?? null
      }
      if (!p) return null
      const merged = mergePending(p, await pendingFor(protocolId))
      await store.set('protocols', merged.id, merged)
      return merged
    },

    async patchItem(protocolId, itemId, patch) {
      const local = await store.get<Protocol>('protocols', protocolId)
      if (local) await store.set('protocols', protocolId, applyPatch(local, itemId, patch))
      const entry: OutboxEntry = { kind: 'patch', protocolId, itemId, patch, ts: Date.now() }
      await store.set('outbox', outboxKey(entry), entry)
      await refreshPending()
      void flush()   // best-effort, nicht awaiten — UI bleibt flüssig
      const current = local?.items.find((i) => i.id === itemId)
      return { ...(current as ProtocolItem), ...patch }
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
