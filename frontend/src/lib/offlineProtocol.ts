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
import type {
  ChecklistItemTemplate, ItemPatchInput, Protocol, ProtocolItem, ProtocolsApi, WartungsPhoto,
} from '../api/types'
import { createKvStore, type KvStore } from './idb'

export type ItemPatch = ItemPatchInput
export type CompleteInput = { signerName: string | null; customerAbsent: boolean; signatureDataUrl: string | null }

export type OutboxEntry =
  | { kind: 'patch'; protocolId: string; itemId: string; patch: ItemPatch; ts: number }
  | { kind: 'complete'; protocolId: string; abschluss: CompleteInput; ts: number }
  // Offline-Start: ein lokal gemintetes Protokoll (Client-Id), das der Server beim
  // Sync unter derselben Id adoptiert. Muss VOR den zugehörigen Patches syncen.
  | { kind: 'start'; protocolId: string; taskId: string; ts: number }
  // Offline-Mangelfoto (025, 1→N): der Blob liegt separat im 'photos'-Store unter
  // `${protocolId}:${photoId}` (LOKALE, stabile Foto-Id); dieser Eintrag markiert den
  // ausstehenden Upload. itemId nur für den Upload-Endpoint (wird ggf. reconciled).
  | { kind: 'photo'; protocolId: string; itemId: string; photoId: string; ts: number }
  // Löschen eines bereits am SERVER liegenden Fotos, offline angestoßen.
  | { kind: 'photo-delete'; protocolId: string; itemId: string; photoId: string; ts: number }
  // ⑤b: Offline-Wartungsfoto (ADR-0053, dokumentierend) — Blob im 'photos'-Store unter
  // `${protocolId}:${photoId}`. Zuordnung optional: an einen Prüfpunkt (itemId) ODER ein
  // freies Teil (partLabel) ODER gar nichts. itemId wird bei Offline-Start reconciled.
  | { kind: 'wphoto'; protocolId: string; itemId?: string; partLabel?: string; photoId: string; ts: number }
  // Löschen eines bereits am SERVER liegenden Wartungsfotos, offline angestoßen.
  | { kind: 'wphoto-delete'; protocolId: string; photoId: string; ts: number }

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

export function outboxKey(
  e: { kind: string; protocolId: string; itemId?: string; photoId?: string }): string {
  // patch je (Protokoll, Punkt): erneutes Bearbeiten VOR dem Sync überschreibt
  // denselben Schlüssel ⇒ nur der letzte Wert reist (lokales Last-Write-Wins).
  if (e.kind === 'patch') return `patch:${e.protocolId}:${e.itemId}`
  if (e.kind === 'photo') return `photo:${e.protocolId}:${e.photoId}`
  if (e.kind === 'photo-delete') return `photodel:${e.protocolId}:${e.photoId}`
  if (e.kind === 'wphoto') return `wphoto:${e.protocolId}:${e.photoId}`
  if (e.kind === 'wphoto-delete') return `wphotodel:${e.protocolId}:${e.photoId}`
  if (e.kind === 'start') return `start:${e.protocolId}`
  return `complete:${e.protocolId}`
}

/** Ablage-Schlüssel des Foto-Blobs im 'photos'-Store — je LOKALER, stabiler Foto-Id
 *  (025). Stabil ⇒ bei der Item-Reconciliation muss der Blob NICHT umziehen. */
function photoBlobKey(protocolId: string, photoId: string): string {
  return `${protocolId}:${photoId}`
}

export function applyPatch(p: Protocol, itemId: string, patch: ItemPatch): Protocol {
  return {
    ...p,
    items: p.items.map((it) => {
      if (it.id !== itemId) return it
      const { defect, ...rest } = patch
      const next: ProtocolItem = { ...it, ...rest }
      // Mangel-Entwurf trägt keine Fotos (die reisen separat) — photoIds vom bisherigen
      // Stand übernehmen, sonst würde die Foto-Sicht lokal verschwinden.
      if ('defect' in patch)
        next.defect = defect ? { ...defect, photoIds: it.defect?.photoIds ?? [] } : null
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
  /** 025: EIN weiteres Mangelfoto hochladen (offline gequeued). Gibt die (lokale) Foto-Id zurück. */
  uploadPhoto(protocolId: string, itemId: string, photo: Blob): Promise<string>
  /** Foto-Ids eines Prüfpunkts (Server + offline ausstehende lokale). */
  listPhotos(protocolId: string, itemId: string): Promise<string[]>
  /** EIN Mangelfoto laden (lokal ausstehend oder Server); null ⇒ keins. */
  getPhoto(protocolId: string, itemId: string, photoId: string): Promise<Blob | null>
  /** EIN Mangelfoto löschen (lokal ausstehend sofort; Server-Foto offline gequeued). */
  deletePhoto(protocolId: string, itemId: string, photoId: string): Promise<void>
  /** ⑤b: EIN Wartungsfoto hochladen (offline gequeued). Gibt die (lokale) Foto-Id zurück. */
  uploadWartungsPhoto(protocolId: string, photo: Blob, opts?: { itemId?: string; partLabel?: string }): Promise<string>
  /** Wartungsfotos der Wartung (Server + offline ausstehende lokale). */
  listWartungsPhotos(protocolId: string): Promise<WartungsPhoto[]>
  /** EIN Wartungsfoto laden (lokal ausstehend oder Server); null ⇒ keins. */
  getWartungsPhoto(protocolId: string, photoId: string): Promise<Blob | null>
  /** EIN Wartungsfoto löschen (lokal ausstehend sofort; Server-Foto offline gequeued). */
  deleteWartungsPhoto(protocolId: string, photoId: string): Promise<void>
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
      (e): e is Extract<OutboxEntry, { kind: 'patch' } | { kind: 'photo' } | { kind: 'photo-delete' }> =>
        (e.kind === 'patch' || e.kind === 'photo' || e.kind === 'photo-delete') && e.protocolId === protocolId,
    )
    for (const e of itemEntries) {
      const pos = posByLocalItem.get(e.itemId)
      const serverItemId = pos === undefined ? undefined : serverItemByPos.get(pos)
      if (!serverItemId || serverItemId === e.itemId) continue
      // Foto-Blobs liegen unter der stabilen LOKALEN Foto-Id ⇒ KEIN Blob-Umzug nötig;
      // nur die itemId des Outbox-Eintrags auf die Server-Item-Id umschlüsseln.
      await store.delete('outbox', outboxKey(e))
      const moved: OutboxEntry = { ...e, itemId: serverItemId }
      await store.set('outbox', outboxKey(moved), moved)
    }
    // ⑤b: Wartungsfotos MIT Prüfpunkt-Zuordnung ebenso umschlüsseln (itemId ist
    // hier optional ⇒ eigener Pass; Fotos ohne itemId brauchen keine Reconciliation).
    const wphotoEntries = (await outboxAll()).filter(
      (e): e is Extract<OutboxEntry, { kind: 'wphoto' }> =>
        e.kind === 'wphoto' && e.protocolId === protocolId && e.itemId !== undefined,
    )
    for (const e of wphotoEntries) {
      const pos = posByLocalItem.get(e.itemId!)
      const serverItemId = pos === undefined ? undefined : serverItemByPos.get(pos)
      if (!serverItemId || serverItemId === e.itemId) continue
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
          const blob = await store.get<Blob>('photos', photoBlobKey(e.protocolId, e.photoId))
          if (blob) await base.uploadPhoto(e.protocolId, e.itemId, blob)
          await store.delete('photos', photoBlobKey(e.protocolId, e.photoId))
        } else if (e.kind === 'photo-delete') {
          await base.deletePhoto(e.protocolId, e.itemId, e.photoId)
        } else if (e.kind === 'wphoto') {
          const blob = await store.get<Blob>('photos', photoBlobKey(e.protocolId, e.photoId))
          if (blob) await base.uploadWartungsPhoto(e.protocolId, blob, { itemId: e.itemId, partLabel: e.partLabel })
          await store.delete('photos', photoBlobKey(e.protocolId, e.photoId))
        } else if (e.kind === 'wphoto-delete') {
          await base.deleteWartungsPhoto(e.protocolId, e.photoId)
        } else if (e.kind === 'complete') {
          const done = await base.complete(e.protocolId, e.abschluss)
          await store.set('protocols', done.id, done)   // echten Abschluss (Hash/Freeze) übernehmen
        }
        await store.delete('outbox', outboxKey(e))
      } catch (err) {
        if (isNetworkError(err)) { set({ online: false }); await refreshPending(); return }
        // Nicht-Netz (409 eingefroren / 404 weg): nie erfolgreich ⇒ raus, aber melden.
        if (e.kind === 'photo' || e.kind === 'wphoto')
          await store.delete('photos', photoBlobKey(e.protocolId, e.photoId))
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
      // 025: jede Aufnahme bekommt eine stabile LOKALE Foto-Id; Blob + Outbox-Eintrag,
      // Upload beim Sync. Reconnect lädt hoch (mit Item-Reconciliation bei Offline-Start).
      const photoId = crypto.randomUUID()
      await store.set('photos', photoBlobKey(protocolId, photoId), photo)
      const entry: OutboxEntry = { kind: 'photo', protocolId, itemId, photoId, ts: Date.now() }
      await store.set('outbox', outboxKey(entry), entry)
      await refreshPending()
      void flush()
      return photoId
    },

    async listPhotos(protocolId, itemId) {
      // Server-Ids (offline ⇒ []) + noch ausstehende lokale Fotos DIESES Prüfpunkts.
      let server: string[] = []
      try { server = await base.listPhotos(protocolId, itemId) }
      catch (err) { if (!isNetworkError(err)) throw err }
      const pending = (await outboxAll())
        .filter((e): e is Extract<OutboxEntry, { kind: 'photo' }> =>
          e.kind === 'photo' && e.protocolId === protocolId && e.itemId === itemId)
        .sort((a, b) => a.ts - b.ts).map((e) => e.photoId)
      const deleting = new Set((await outboxAll())
        .filter((e) => e.kind === 'photo-delete' && e.protocolId === protocolId)
        .map((e) => (e as Extract<OutboxEntry, { kind: 'photo-delete' }>).photoId))
      return [...server.filter((id) => !deleting.has(id)), ...pending]
    },

    async getPhoto(protocolId, itemId, photoId) {
      // Lokal ausstehend ⇒ lokaler Blob; sonst vom Server (offline ⇒ null).
      const local = await store.get<Blob>('photos', photoBlobKey(protocolId, photoId))
      if (local) return local
      try { return await base.getPhoto(protocolId, itemId, photoId) }
      catch (err) { if (isNetworkError(err)) return null; throw err }
    },

    async deletePhoto(protocolId, itemId, photoId) {
      // Noch nicht hochgeladen (lokaler Blob + 'photo'-Eintrag) ⇒ beides lokal weg,
      // nie hochladen. Sonst Server-Foto: online direkt, offline als 'photo-delete' queuen.
      const localBlob = await store.get<Blob>('photos', photoBlobKey(protocolId, photoId))
      if (localBlob) {
        await store.delete('photos', photoBlobKey(protocolId, photoId))
        await store.delete('outbox', outboxKey({ kind: 'photo', protocolId, itemId, photoId }))
        await refreshPending()
        return
      }
      try {
        await base.deletePhoto(protocolId, itemId, photoId)
      } catch (err) {
        if (!isNetworkError(err)) throw err
        const entry: OutboxEntry = { kind: 'photo-delete', protocolId, itemId, photoId, ts: Date.now() }
        await store.set('outbox', outboxKey(entry), entry)
        await refreshPending()
        void flush()
      }
    },

    // ⑤b: Wartungsfotos exakt wie die Mangelfotos — zuerst lokal (Blob + Outbox),
    // Upload beim Sync. Unterschied: Zuordnung ist optional (Prüfpunkt/freies Teil/keins)
    // und reist als itemId/partLabel im Outbox-Eintrag mit.
    async uploadWartungsPhoto(protocolId, photo, opts) {
      const photoId = crypto.randomUUID()
      await store.set('photos', photoBlobKey(protocolId, photoId), photo)
      const entry: OutboxEntry = {
        kind: 'wphoto', protocolId, itemId: opts?.itemId, partLabel: opts?.partLabel, photoId, ts: Date.now(),
      }
      await store.set('outbox', outboxKey(entry), entry)
      await refreshPending()
      void flush()
      return photoId
    },

    async listWartungsPhotos(protocolId) {
      // Server-Fotos (offline ⇒ []) + noch ausstehende lokale, minus offline gelöschte.
      let server: WartungsPhoto[] = []
      try { server = await base.listWartungsPhotos(protocolId) }
      catch (err) { if (!isNetworkError(err)) throw err }
      const pending = (await outboxAll())
        .filter((e): e is Extract<OutboxEntry, { kind: 'wphoto' }> =>
          e.kind === 'wphoto' && e.protocolId === protocolId)
        .sort((a, b) => a.ts - b.ts)
        .map((e) => ({
          id: e.photoId, itemId: e.itemId ?? null, itemLabel: null,
          partLabel: e.partLabel ?? null, createdAt: new Date(e.ts).toISOString(),
        } satisfies WartungsPhoto))
      const deleting = new Set((await outboxAll())
        .filter((e) => e.kind === 'wphoto-delete' && e.protocolId === protocolId)
        .map((e) => (e as Extract<OutboxEntry, { kind: 'wphoto-delete' }>).photoId))
      return [...server.filter((p) => !deleting.has(p.id)), ...pending]
    },

    async getWartungsPhoto(protocolId, photoId) {
      // Lokal ausstehend ⇒ lokaler Blob; sonst vom Server (offline ⇒ null).
      const local = await store.get<Blob>('photos', photoBlobKey(protocolId, photoId))
      if (local) return local
      try { return await base.getWartungsPhoto(protocolId, photoId) }
      catch (err) { if (isNetworkError(err)) return null; throw err }
    },

    async deleteWartungsPhoto(protocolId, photoId) {
      // Noch nicht hochgeladen (lokaler Blob + 'wphoto'-Eintrag) ⇒ beides lokal weg.
      // Sonst Server-Foto: online direkt, offline als 'wphoto-delete' queuen.
      const localBlob = await store.get<Blob>('photos', photoBlobKey(protocolId, photoId))
      if (localBlob) {
        await store.delete('photos', photoBlobKey(protocolId, photoId))
        await store.delete('outbox', outboxKey({ kind: 'wphoto', protocolId, photoId }))
        await refreshPending()
        return
      }
      try {
        await base.deleteWartungsPhoto(protocolId, photoId)
      } catch (err) {
        if (!isNetworkError(err)) throw err
        const entry: OutboxEntry = { kind: 'wphoto-delete', protocolId, photoId, ts: Date.now() }
        await store.set('outbox', outboxKey(entry), entry)
        await refreshPending()
        void flush()
      }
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
        defect: patch.defect ? { ...patch.defect, photoIds: [] } : null,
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
