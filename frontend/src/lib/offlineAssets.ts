// ADR-0023 (Offline-Schreiben von Anlagen-Stammdaten) — kehrt ADR-0014 für Anlagen um.
//
// Prinzip wie bei der Protokoll-Outbox (offlineProtocol.ts): JEDE Anlagen-Mutation
// wird zuerst lokal (IndexedDB) festgeschrieben und in eine SEPARATE Outbox gelegt;
// der Server-Schreibvorgang folgt best-effort und wird beim nächsten Netz nachgeholt.
//
// Besonderheiten gegenüber Protokollen:
//  * Drei kinds: create / update / delete.
//  * Offline CREATE mintet eine lokale Id; beim Sync vergibt der Server eine ECHTE
//    Id ⇒ ausstehende update/delete auf die lokale Id werden auf die Server-Id
//    umgeschlüsselt (Reconciliation, analog zur Positions-Reconciliation der Items).
//  * UPDATE ist ein feldweiser Merge (nur geänderte Felder); der Server löst
//    Feldkonflikte per LWW auf und meldet sie — die Meldung landet im Sync-Status.
//  * DELETE ist ein Tombstone; ein Löschkonflikt (409) wird gemeldet, der Eintrag
//    verworfen (der Nutzer entscheidet neu).
import { ApiError } from '../api/http/client'
import type { Asset, AssetInput, AssetMergeSpec, AssetsApi } from '../api/types'
import { createKvStore, type KvStore } from './idb'
import type { SyncStatus } from './offlineProtocol'

const LIST = 'assets'          // Store: gecachte Server-Liste je Objekt (key `list:<propertyId>`)
const OUTBOX = 'assetOutbox'   // Store: ausstehende Anlagen-Schreibvorgänge

export type AssetOutboxEntry =
  | { kind: 'create'; localId: string; propertyId: string; input: AssetInput; ts: number }
  | { kind: 'update'; assetId: string; propertyId: string; spec: AssetMergeSpec; ts: number }
  | { kind: 'delete'; assetId: string; propertyId: string; baseUpdatedAt: string; ts: number }

export function assetOutboxKey(e: AssetOutboxEntry): string {
  if (e.kind === 'create') return `create:${e.localId}`
  return `${e.kind}:${e.assetId}`   // update/delete je Anlage: LWW auf demselben Schlüssel
}

const listKey = (propertyId: string) => `list:${propertyId}`

export function isNetworkError(err: unknown): boolean {
  return err instanceof ApiError && err.status === 0
}

/** Ausstehende Outbox-Einträge eines Objekts über die (gecachte) Server-Liste legen:
 *  create ⇒ lokale Anlage anhängen, update ⇒ Felder anwenden, delete ⇒ entfernen.
 *  Rein (unit-getestet), damit die Offline-Sicht die eigenen Schreibvorgänge zeigt. */
export function overlayPending(list: Asset[], entries: AssetOutboxEntry[], propertyId: string): Asset[] {
  const own = entries.filter((e) => e.propertyId === propertyId).sort((a, b) => a.ts - b.ts)
  let out = [...list]
  for (const e of own) {
    if (e.kind === 'create') {
      const local: Asset = {
        id: e.localId, propertyId: e.propertyId,
        roomId: e.input.roomId, categoryId: e.input.categoryId, label: e.input.label,
        manufacturer: e.input.manufacturer, model: e.input.model,
        serialNumber: e.input.serialNumber, installedOn: e.input.installedOn,
        updatedAt: new Date(e.ts).toISOString(),
      }
      out = [...out.filter((a) => a.id !== e.localId), local]
    } else if (e.kind === 'update') {
      out = out.map((a) => (a.id === e.assetId ? applyMergePatch(a, e.spec) : a))
    } else {
      out = out.filter((a) => a.id !== e.assetId)
    }
  }
  return out.sort((a, b) => a.label.localeCompare(b.label))
}

/** Nur die geänderten Felder eines Merge-Patches lokal anwenden (optimistische Sicht). */
export function applyMergePatch(a: Asset, spec: AssetMergeSpec): Asset {
  const next = { ...a }
  for (const k of spec.changedFields)
    (next as unknown as Record<string, unknown>)[k] = (spec.patch as unknown as Record<string, unknown>)[k]
  return next
}

function mergeConflictMessage(fields: string[]): string {
  return `Felder zwischenzeitlich auch am Server geändert (zusammengeführt): ${fields.join(', ')}.`
}

export interface OfflineAssets {
  assetsByProperty(propertyId: string): Promise<Asset[]>
  createAsset(input: AssetInput): Promise<Asset>
  /** Feldweiser Merge; gibt die (optimistische bzw. Server-)Anlage + gemeldete Konflikte zurück. */
  updateAssetMerge(assetId: string, propertyId: string, spec: AssetMergeSpec): Promise<{ asset: Asset; conflicts: string[] }>
  deleteAsset(assetId: string, propertyId: string, baseUpdatedAt: string): Promise<void>
  flush(): Promise<void>
  subscribe(listener: (s: SyncStatus) => void): () => void
  getStatus(): SyncStatus
}

export function createOfflineAssets(base: AssetsApi, store: KvStore = createKvStore()): OfflineAssets {
  const listeners = new Set<(s: SyncStatus) => void>()
  let status: SyncStatus = {
    online: typeof navigator === 'undefined' ? true : navigator.onLine,
    pending: 0, error: null,
  }
  const emit = () => listeners.forEach((l) => l(status))
  const set = (p: Partial<SyncStatus>) => { status = { ...status, ...p }; emit() }

  const outboxAll = () => store.all<AssetOutboxEntry>(OUTBOX)
  const refreshPending = async () => set({ pending: (await outboxAll()).length })
  const cachedList = async (pid: string) => (await store.get<Asset[]>(LIST, listKey(pid))) ?? []
  const queue = async (e: AssetOutboxEntry) => {
    await store.set(OUTBOX, assetOutboxKey(e), e)
    await refreshPending()
    void flush()
  }

  // Nach dem CREATE-Sync trägt die Anlage eine echte Server-Id. Ausstehende
  // update/delete auf die LOKALE Id auf die Server-Id umschlüsseln (sonst 404).
  async function remapAssetId(localId: string, serverId: string): Promise<void> {
    const entries = (await outboxAll()).filter(
      (e): e is Extract<AssetOutboxEntry, { kind: 'update' | 'delete' }> =>
        (e.kind === 'update' || e.kind === 'delete') && e.assetId === localId,
    )
    for (const e of entries) {
      await store.delete(OUTBOX, assetOutboxKey(e))
      const moved = { ...e, assetId: serverId } as AssetOutboxEntry
      await store.set(OUTBOX, assetOutboxKey(moved), moved)
    }
  }

  // Cache-Pflege: Server-Anlage in die gecachte Liste ihres Objekts einpflegen/
  // entfernen, damit die Sicht auch ohne sofortigen Refetch stimmt.
  async function cacheUpsert(pid: string, asset: Asset): Promise<void> {
    const list = await cachedList(pid)
    await store.set(LIST, listKey(pid), [...list.filter((a) => a.id !== asset.id), asset])
  }
  async function cacheRemove(pid: string, assetId: string): Promise<void> {
    await store.set(LIST, listKey(pid), (await cachedList(pid)).filter((a) => a.id !== assetId))
  }

  async function doFlush(): Promise<void> {
    // Pass 1: CREATES zuerst — Server vergibt echte Id; update/delete darauf umschlüsseln.
    const creates = (await outboxAll())
      .filter((e): e is Extract<AssetOutboxEntry, { kind: 'create' }> => e.kind === 'create')
      .sort((a, b) => a.ts - b.ts)
    for (const e of creates) {
      try {
        const real = await base.createAsset(e.input)
        await remapAssetId(e.localId, real.id)
        await cacheUpsert(e.propertyId, real)
        await store.delete(OUTBOX, assetOutboxKey(e))
      } catch (err) {
        if (isNetworkError(err)) { set({ online: false }); await refreshPending(); return }
        await store.delete(OUTBOX, assetOutboxKey(e))
        set({ error: assetErrorMessage(err) })
      }
    }

    // Pass 2: updates + deletes (auf echte Ids gemappt), ts-geordnet.
    const rest = (await outboxAll())
      .filter((e) => e.kind !== 'create')
      .sort((a, b) => a.ts - b.ts) as Extract<AssetOutboxEntry, { kind: 'update' | 'delete' }>[]
    for (const e of rest) {
      try {
        if (e.kind === 'update') {
          const outcome = await base.updateAssetMerge(e.assetId, e.spec)
          await cacheUpsert(e.propertyId, outcome.asset)
          if (outcome.conflicts.length > 0) set({ error: mergeConflictMessage(outcome.conflicts) })
        } else {
          await base.deleteAsset(e.assetId, e.baseUpdatedAt)
          await cacheRemove(e.propertyId, e.assetId)
        }
        await store.delete(OUTBOX, assetOutboxKey(e))
      } catch (err) {
        if (isNetworkError(err)) { set({ online: false }); await refreshPending(); return }
        // 409 (Löschkonflikt) / 404 (weg): nie erfolgreich ⇒ Eintrag raus + melden.
        await store.delete(OUTBOX, assetOutboxKey(e))
        set({ error: assetErrorMessage(err) })
      }
    }
    set({ online: true })
    await refreshPending()
  }

  // Flushes serialisieren (Kette), nie überlappen — wie bei den Protokollen.
  let chain: Promise<void> = Promise.resolve()
  function flush(): Promise<void> {
    chain = chain.then(doFlush, doFlush)
    return chain
  }

  return {
    subscribe(l) { listeners.add(l); l(status); return () => { listeners.delete(l) } },
    getStatus: () => status,
    flush,

    async assetsByProperty(propertyId) {
      let list: Asset[]
      try {
        list = await base.assetsByProperty(propertyId)
        await store.set(LIST, listKey(propertyId), list)
        set({ online: true })
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
        list = await cachedList(propertyId)
      }
      return overlayPending(list, await outboxAll(), propertyId)
    },

    async createAsset(input) {
      try {
        const created = await base.createAsset(input)
        await cacheUpsert(input.propertyId, created)
        set({ online: true })
        return created
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
        const localId = crypto.randomUUID()
        const local: Asset = { id: localId, updatedAt: new Date().toISOString(), ...input }
        await queue({ kind: 'create', localId, propertyId: input.propertyId, input, ts: Date.now() })
        return local
      }
    },

    async updateAssetMerge(assetId, propertyId, spec) {
      try {
        const outcome = await base.updateAssetMerge(assetId, spec)
        await cacheUpsert(propertyId, outcome.asset)
        set({ online: true })
        if (outcome.conflicts.length > 0) set({ error: mergeConflictMessage(outcome.conflicts) })
        return outcome
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
        await queue({ kind: 'update', assetId, propertyId, spec, ts: Date.now() })
        // Optimistisch: den geänderten Stand aus der gecachten Liste zurückgeben.
        const cur = (await cachedList(propertyId)).find((a) => a.id === assetId)
        const asset = cur ? applyMergePatch(cur, spec)
          : ({ id: assetId, propertyId, roomId: null, categoryId: null, label: spec.patch.label ?? '',
               manufacturer: null, model: null, serialNumber: null, installedOn: null,
               updatedAt: new Date().toISOString() } satisfies Asset)
        return { asset, conflicts: [] }
      }
    },

    async deleteAsset(assetId, propertyId, baseUpdatedAt) {
      try {
        await base.deleteAsset(assetId, baseUpdatedAt)
        await cacheRemove(propertyId, assetId)
        set({ online: true })
      } catch (err) {
        if (!isNetworkError(err)) throw err
        set({ online: false })
        await queue({ kind: 'delete', assetId, propertyId, baseUpdatedAt, ts: Date.now() })
      }
    },
  }
}

function assetErrorMessage(err: unknown): string {
  if (err instanceof ApiError && err.status === 409)
    return 'Löschkonflikt — die Anlage wurde zwischenzeitlich geändert; Löschung nicht übernommen.'
  if (err instanceof ApiError && err.status === 404)
    return 'Anlage nicht mehr gefunden — Änderung nicht übernommen.'
  return err instanceof ApiError ? err.message : 'Synchronisierung fehlgeschlagen.'
}
