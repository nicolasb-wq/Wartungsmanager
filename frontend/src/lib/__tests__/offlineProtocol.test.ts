// @vitest-environment node
import { describe, expect, it } from 'vitest'
import { ApiError } from '../../api/http/client'
import type { Protocol, ProtocolItem, ProtocolsApi } from '../../api/types'
import { MemoryStore } from '../idb'
import {
  applyPatch, createOfflineProtocols, mergePending, OfflineChecklistMissingError,
  outboxKey, type OutboxEntry,
} from '../offlineProtocol'
import type { ChecklistItemTemplate } from '../../api/types'

function proto(): Protocol {
  const item = (id: string): ProtocolItem => ({
    id, label: id, itemType: 'check', unit: null,
    result: null, measuredValue: null, note: null, defect: null,
  } as unknown as ProtocolItem)
  return { id: 'p1', status: 'draft', items: [item('a'), item('b')] } as unknown as Protocol
}

/** Minimaler Fake-Server mit umschaltbarem „offline" und Konflikt. */
class FakeBase {
  server = proto()
  offline = false
  conflict = false
  patchCalls = 0
  completeCalls = 0
  private net<T>(fn: () => T): T {
    if (this.offline) throw new ApiError(0, 'Netzwerkfehler')
    return fn()
  }
  get = async (id: string) => this.net(() => (id === this.server.id ? structuredClone(this.server) : null))
  patchItem = async (_id: string, itemId: string, patch: Record<string, unknown>) => this.net(() => {
    if (this.conflict) throw new ApiError(409, 'eingefroren')
    this.patchCalls++
    this.server = applyPatch(this.server, itemId, patch)
    return this.server.items.find((i) => i.id === itemId)!
  })
  complete = async (_id: string, a: { signerName: string | null; customerAbsent: boolean; signatureDataUrl: string | null }) =>
    this.net(() => {
      this.completeCalls++
      this.server = { ...this.server, status: 'completed', contentHash: 'HASH', ...a } as Protocol
      return this.server
    })
  start = async () => proto()
  findDraftByTask = async () => null
  photoUploads: { itemId: string; size: number }[] = []
  uploadPhoto = async (_id: string, itemId: string, photo: Blob) =>
    this.net(() => { this.photoUploads.push({ itemId, size: photo.size }); return `srv-${this.photoUploads.length}` })
  listPhotos = async () => this.net(() => [] as string[])
  getPhoto = async () => this.net(() => null)
  deletePhoto = async () => this.net(() => undefined)
  // ⑤b: Wartungsfoto-Ablage im Fake-Server (mit optionaler Teil-Zuordnung).
  wphotos: { id: string; itemId: string | null; partLabel: string | null }[] = []
  listWartungsPhotos = async () => this.net(() =>
    this.wphotos.map((p) => ({ id: p.id, itemId: p.itemId, itemLabel: null, partLabel: p.partLabel, createdAt: '' })))
  uploadWartungsPhoto = async (_id: string, photo: Blob, opts?: { itemId?: string; partLabel?: string }) =>
    this.net(() => {
      const id = `wsrv-${this.wphotos.length + 1}`
      this.wphotos.push({ id, itemId: opts?.itemId ?? null, partLabel: opts?.partLabel ?? null })
      this.wUploads.push({ itemId: opts?.itemId, partLabel: opts?.partLabel, size: photo.size })
      return id
    })
  wUploads: { itemId?: string; partLabel?: string; size: number }[] = []
  getWartungsPhoto = async () => this.net(() => null)
  deleteWartungsPhoto = async (_id: string, photoId: string) =>
    this.net(() => { this.wphotos = this.wphotos.filter((p) => p.id !== photoId) })
  listDefects = async () => []
  setDefectStatus = async () => ({} as never)
  downloadPdf = async () => new Blob()
}

const mk = () => { const base = new FakeBase(); return { base, off: createOfflineProtocols(base as unknown as ProtocolsApi, new MemoryStore()) } }

describe('offlineProtocol — reine Helfer', () => {
  it('applyPatch trifft nur das Ziel-Item', () => {
    const p = applyPatch(proto(), 'a', { result: 'ok' })
    expect(p.items.find((i) => i.id === 'a')!.result).toBe('ok')
    expect(p.items.find((i) => i.id === 'b')!.result).toBeNull()
  })
  it('mergePending legt Patches in ts-Reihenfolge übereinander', () => {
    const entries: OutboxEntry[] = [
      { kind: 'patch', protocolId: 'p1', itemId: 'a', patch: { result: 'ok' }, ts: 2 },
      { kind: 'patch', protocolId: 'p1', itemId: 'a', patch: { result: 'defect' }, ts: 1 },
    ]
    expect(mergePending(proto(), entries).items.find((i) => i.id === 'a')!.result).toBe('ok') // ts=2 gewinnt
  })
  it('outboxKey trennt patch (je Item) von complete (je Protokoll)', () => {
    expect(outboxKey({ kind: 'patch', protocolId: 'p1', itemId: 'a' })).toBe('patch:p1:a')
    expect(outboxKey({ kind: 'complete', protocolId: 'p1' })).toBe('complete:p1')
  })
})

describe('offlineProtocol — Dekorator', () => {
  it('online: patch synchronisiert sofort, Outbox leert', async () => {
    const { base, off } = mk()
    await off.get('p1')   // lokalen Stand seeden
    await off.patchItem('p1', 'a', { result: 'ok' })
    await off.flush()
    expect(base.patchCalls).toBe(1)
    expect(base.server.items.find((i) => i.id === 'a')!.result).toBe('ok')
    expect(off.getStatus().pending).toBe(0)
  })

  it('offline: kein Datenverlust — Änderung bleibt, get liefert lokal, Reconnect synct', async () => {
    const { base, off } = mk()
    await off.get('p1')
    base.offline = true
    await off.patchItem('p1', 'a', { result: 'defect' })   // im Funkloch
    expect(off.getStatus().pending).toBe(1)
    expect(base.patchCalls).toBe(0)                         // nichts ging raus
    const local = await off.get('p1')                       // offline lesen
    expect(local!.items.find((i) => i.id === 'a')!.result).toBe('defect')

    base.offline = false                                    // Verbindung zurück
    await off.flush()
    expect(base.patchCalls).toBe(1)
    expect(base.server.items.find((i) => i.id === 'a')!.result).toBe('defect')
    expect(off.getStatus().pending).toBe(0)
  })

  it('offline-Abschluss wird gequeued und beim Sync echt abgeschlossen', async () => {
    const { base, off } = mk()
    await off.get('p1')
    base.offline = true
    const local = await off.complete('p1', { signerName: 'Kunde', customerAbsent: false, signatureDataUrl: 'sig' })
    expect(local.status).toBe('draft')                      // noch nicht wirklich abgeschlossen
    expect(await off.hasPendingComplete('p1')).toBe(true)

    base.offline = false
    await off.flush()
    expect(base.completeCalls).toBe(1)
    expect(base.server.status).toBe('completed')
    expect(await off.hasPendingComplete('p1')).toBe(false)
  })

  it('Konflikt (409): Eintrag wird verworfen und als Fehler gemeldet', async () => {
    const { base, off } = mk()
    await off.get('p1')
    base.offline = true
    await off.patchItem('p1', 'a', { result: 'ok' })
    base.offline = false
    base.conflict = true                                    // Server hat inzwischen eingefroren
    await off.flush()
    expect(off.getStatus().pending).toBe(0)                 // Eintrag raus (nie erfolgreich)
    expect(off.getStatus().error).toMatch(/abgeschlossen/i)
  })

  it('offline-Foto: lokal gehalten (getPhoto), bei Reconnect hochgeladen (ADR-0022)', async () => {
    const { base, off } = mk()
    await off.get('p1')
    base.offline = true
    const blob = new Blob([new Uint8Array([1, 2, 3, 4])], { type: 'image/jpeg' })
    const photoId = await off.uploadPhoto('p1', 'a', blob)
    expect(off.getStatus().pending).toBe(1)
    expect(base.photoUploads).toHaveLength(0)                    // offline ⇒ nichts hoch
    expect(await off.getPhoto('p1', 'a', photoId)).toBe(blob)    // offline ⇒ lokaler Blob
    expect(await off.listPhotos('p1', 'a')).toContain(photoId)   // ausstehendes Foto sichtbar

    base.offline = false
    await off.flush()
    expect(base.photoUploads).toEqual([{ itemId: 'a', size: 4 }])
    expect(off.getStatus().pending).toBe(0)
  })

  it('⑤b offline-Wartungsfoto: lokal gehalten, in der Liste sichtbar, bei Reconnect mit Teil-Zuordnung hoch', async () => {
    const { base, off } = mk()
    await off.get('p1')
    base.offline = true
    const blob = new Blob([new Uint8Array([5, 6, 7])], { type: 'image/jpeg' })
    const photoId = await off.uploadWartungsPhoto('p1', blob, { itemId: 'a' })
    expect(off.getStatus().pending).toBe(1)
    expect(base.wUploads).toHaveLength(0)                        // offline ⇒ nichts hoch
    expect(await off.getWartungsPhoto('p1', photoId)).toBe(blob) // offline ⇒ lokaler Blob
    const listed = await off.listWartungsPhotos('p1')           // ausstehendes Foto sichtbar
    expect(listed.map((p) => p.id)).toContain(photoId)
    expect(listed.find((p) => p.id === photoId)!.itemId).toBe('a')

    base.offline = false
    await off.flush()
    expect(base.wUploads).toEqual([{ itemId: 'a', partLabel: undefined, size: 3 }])
    expect(off.getStatus().pending).toBe(0)
  })

  it('⑤b: freies Teil (partLabel, kein itemId) reist mit; Merge zeigt Server + Ausstehende ohne Doppel', async () => {
    const { base, off } = mk()
    // Ein bereits am Server liegendes Foto …
    base.wphotos.push({ id: 'wsrv-9', itemId: null, partLabel: 'Pumpe' })
    base.offline = true
    await off.uploadWartungsPhoto('p1', new Blob([new Uint8Array([1])]), { partLabel: 'Kessel' })
    const listed = await off.listWartungsPhotos('p1')
    expect(listed.map((p) => p.partLabel)).toEqual(['Kessel'])  // offline: nur das Ausstehende (Server unerreichbar)

    base.offline = false
    const online = await off.listWartungsPhotos('p1')                            // … jetzt echt gemerged
    expect(online.filter((p) => p.partLabel === 'Pumpe')).toHaveLength(1)        // Server-Foto einmal
    await off.flush()
    expect(base.wUploads).toEqual([{ itemId: undefined, partLabel: 'Kessel', size: 1 }])
  })

  it('⑤b: offline aufgenommenes Wartungsfoto lokal wieder löschen ⇒ nichts geht raus', async () => {
    const { base, off } = mk()
    await off.get('p1')
    base.offline = true
    const photoId = await off.uploadWartungsPhoto('p1', new Blob([new Uint8Array([1, 2])]), {})
    expect(off.getStatus().pending).toBe(1)
    await off.deleteWartungsPhoto('p1', photoId)                 // vor dem Sync verworfen
    expect(off.getStatus().pending).toBe(0)
    expect(await off.getWartungsPhoto('p1', photoId)).toBeNull()

    base.offline = false
    await off.flush()
    expect(base.wUploads).toHaveLength(0)                        // wurde nie hochgeladen
  })

  it('⑤b: Server-Wartungsfoto offline löschen ⇒ gequeued, aus der Liste verschwunden, Reconnect löscht wirklich', async () => {
    const { base, off } = mk()
    base.wphotos.push({ id: 'wsrv-1', itemId: null, partLabel: 'Ventil' })
    base.offline = true
    await off.deleteWartungsPhoto('p1', 'wsrv-1')                // offline angestoßen
    base.offline = false
    expect((await off.listWartungsPhotos('p1')).map((p) => p.id)).not.toContain('wsrv-1')
    await off.flush()
    expect(base.wphotos.map((p) => p.id)).not.toContain('wsrv-1')  // Server-Foto weg
    expect(off.getStatus().pending).toBe(0)
  })
})

// ---- Offline-Start (Ansatz A): Positions-Reconciliation ----
// Der Fake-Server vergibt beim Start EIGENE Item-Ids (srv-<position>) — anders als
// die offline lokal gebauten. Genau das muss die Reconciliation überbrücken.
class StartServer {
  offline = false
  protocols = new Map<string, Protocol>()
  patchedItemIds: string[] = []
  startCalls = 0
  private net<T>(fn: () => T): T { if (this.offline) throw new ApiError(0, 'net'); return fn() }
  start = async (taskId: string, protocolId: string) => this.net(() => {
    this.startCalls++
    let p = this.protocols.get(protocolId)
    if (!p) {
      p = {
        id: protocolId, taskId, status: 'draft',
        items: [10, 20].map((pos) => ({
          id: `srv-${pos}`, position: pos, label: `L${pos}`, itemType: 'check', unit: null,
          result: null, measuredValue: null, note: null, defect: null,
        })),
      } as unknown as Protocol
      this.protocols.set(protocolId, p)
    }
    return structuredClone(p)
  })
  get = async (id: string) => this.net(() => (this.protocols.has(id) ? structuredClone(this.protocols.get(id)!) : null))
  patchItem = async (id: string, itemId: string, patch: Record<string, unknown>) => this.net(() => {
    this.patchedItemIds.push(itemId)
    const p = this.protocols.get(id)!
    p.items = p.items.map((it) => (it.id === itemId ? { ...it, ...patch } : it))
    return p.items.find((i) => i.id === itemId)!
  })
  photoUploads: { itemId: string; size: number }[] = []
  uploadPhoto = async (_id: string, itemId: string, photo: Blob) =>
    this.net(() => { this.photoUploads.push({ itemId, size: photo.size }); return `srv-${this.photoUploads.length}` })
  listPhotos = async () => this.net(() => [] as string[])
  getPhoto = async () => this.net(() => null)
  deletePhoto = async () => this.net(() => undefined)
  wUploads: { itemId?: string; partLabel?: string; size: number }[] = []
  uploadWartungsPhoto = async (_id: string, photo: Blob, opts?: { itemId?: string; partLabel?: string }) =>
    this.net(() => { this.wUploads.push({ itemId: opts?.itemId, partLabel: opts?.partLabel, size: photo.size }); return `wsrv-${this.wUploads.length}` })
  listWartungsPhotos = async () => this.net(() => [] as never[])
  getWartungsPhoto = async () => this.net(() => null)
  deleteWartungsPhoto = async () => this.net(() => undefined)
  findDraftByTask = async () => this.net(() => null)
  getChecklist = async () => []
  complete = async () => { throw new Error('n/a') }
  listDefects = async () => []
  setDefectStatus = async () => ({} as never)
  downloadPdf = async () => new Blob()
}

const CHECKLIST: ChecklistItemTemplate[] = [
  { position: 10, label: 'L10', itemType: 'check', unit: null },
  { position: 20, label: 'L20', itemType: 'check', unit: null },
]

describe('offlineProtocol — Offline-Start + Reconciliation', () => {
  it('online: startOrResume geht direkt an den Server, ohne Outbox', async () => {
    const base = new StartServer(); const store = new MemoryStore()
    const off = createOfflineProtocols(base as unknown as ProtocolsApi, store)
    const p = await off.startOrResume('task1', CHECKLIST)
    expect(base.startCalls).toBe(1)
    expect(p.items).toHaveLength(2)
    expect((await store.all('outbox'))).toHaveLength(0)   // nichts gequeued
  })

  it('offline: baut lokales Gerüst, Reconnect adoptiert es UND schlüsselt Patches auf echte Item-Ids um', async () => {
    const base = new StartServer(); const store = new MemoryStore()
    const off = createOfflineProtocols(base as unknown as ProtocolsApi, store)

    base.offline = true
    const local = await off.startOrResume('task1', CHECKLIST)   // im Funkloch starten
    expect(local.items).toHaveLength(2)
    const localItem20 = local.items.find((i) => i.position === 20)!
    expect(localItem20.id).not.toMatch(/^srv-/)                 // lokale (Client-)Id
    await off.patchItem(local.id, localItem20.id, { result: 'ok' })   // offline erfassen
    expect(await off.get(local.id).then((p) => p!.items.find((i) => i.position === 20)!.result)).toBe('ok')

    base.offline = false
    await off.flush()

    expect(base.startCalls).toBe(1)                            // Start beim Sync adoptiert
    expect(base.patchedItemIds).toContain('srv-20')           // Patch auf ECHTE Server-Id gemappt
    expect(base.patchedItemIds).not.toContain(localItem20.id) // NICHT auf die lokale Id
    expect(await store.all('outbox')).toHaveLength(0)          // Outbox geleert
    expect(off.getStatus().pending).toBe(0)
    const synced = await off.get(local.id)                     // liefert jetzt den Serverstand
    expect(synced!.items.find((i) => i.position === 20)!.result).toBe('ok')
  })

  it('offline OHNE gecachte Checkliste: klarer Fehler statt leerem Protokoll', async () => {
    const base = new StartServer(); const store = new MemoryStore()
    const off = createOfflineProtocols(base as unknown as ProtocolsApi, store)
    base.offline = true
    await expect(off.startOrResume('task1', [])).rejects.toBeInstanceOf(OfflineChecklistMissingError)
  })

  it('offline-Start + Foto: Reconnect lädt das Foto auf die ECHTE Server-Item-Id', async () => {
    const base = new StartServer(); const store = new MemoryStore()
    const off = createOfflineProtocols(base as unknown as ProtocolsApi, store)
    base.offline = true
    const local = await off.startOrResume('task1', CHECKLIST)          // im Funkloch starten
    const localItem20 = local.items.find((i) => i.position === 20)!
    await off.uploadPhoto(local.id, localItem20.id, new Blob([new Uint8Array([9, 9, 9])], { type: 'image/jpeg' }))

    base.offline = false
    await off.flush()
    // Start adoptiert das Protokoll (echte Item-Ids), das Foto wird per POSITION
    // von der lokalen auf die Server-Item-Id (srv-20) umgeschlüsselt und hochgeladen.
    expect(base.photoUploads).toEqual([{ itemId: 'srv-20', size: 3 }])
    expect(await store.all('outbox')).toHaveLength(0)
  })

  it('⑤b offline-Start + Wartungsfoto MIT Teil: Reconnect schlüsselt itemId auf die Server-Id um', async () => {
    const base = new StartServer(); const store = new MemoryStore()
    const off = createOfflineProtocols(base as unknown as ProtocolsApi, store)
    base.offline = true
    const local = await off.startOrResume('task1', CHECKLIST)
    const localItem20 = local.items.find((i) => i.position === 20)!
    await off.uploadWartungsPhoto(local.id, new Blob([new Uint8Array([7, 7])]), { itemId: localItem20.id })

    base.offline = false
    await off.flush()
    // Wie beim Mangelfoto: die lokale Item-Id wird per Position auf srv-20 gemappt.
    expect(base.wUploads).toEqual([{ itemId: 'srv-20', partLabel: undefined, size: 2 }])
    expect(await store.all('outbox')).toHaveLength(0)
  })

  it('⑤b offline-Start + Wartungsfoto OHNE Teil: lädt ohne itemId hoch (keine Reconciliation nötig)', async () => {
    const base = new StartServer(); const store = new MemoryStore()
    const off = createOfflineProtocols(base as unknown as ProtocolsApi, store)
    base.offline = true
    const local = await off.startOrResume('task1', CHECKLIST)
    await off.uploadWartungsPhoto(local.id, new Blob([new Uint8Array([4])]), { partLabel: 'Freies Teil' })

    base.offline = false
    await off.flush()
    expect(base.wUploads).toEqual([{ itemId: undefined, partLabel: 'Freies Teil', size: 1 }])
    expect(await store.all('outbox')).toHaveLength(0)
  })
})
