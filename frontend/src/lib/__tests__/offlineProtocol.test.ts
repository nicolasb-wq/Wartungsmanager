// @vitest-environment node
import { describe, expect, it } from 'vitest'
import { ApiError } from '../../api/http/client'
import type { Protocol, ProtocolItem, ProtocolsApi } from '../../api/types'
import { MemoryStore } from '../idb'
import {
  applyPatch, createOfflineProtocols, mergePending, outboxKey, type OutboxEntry,
} from '../offlineProtocol'

function proto(): Protocol {
  const item = (id: string): ProtocolItem => ({
    id, label: id, itemType: 'boolean', unit: null,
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
})
