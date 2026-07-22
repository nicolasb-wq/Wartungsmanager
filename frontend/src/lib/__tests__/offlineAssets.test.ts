// @vitest-environment node
import { describe, expect, it } from 'vitest'
import { createOfflineAssets, overlayPending, type AssetOutboxEntry } from '../offlineAssets'
import { createMockAssets } from '../../api/mockAssets'
import { ApiError } from '../../api/http/client'
import { MemoryStore } from '../idb'
import type { AssetInput, AssetsApi } from '../../api/types'

const input = (over: Partial<AssetInput> = {}): AssetInput => ({
  propertyId: 'p1', roomId: null, categoryId: null, label: 'Kessel',
  manufacturer: null, model: null, serialNumber: null, installedOn: null, ...over,
})

// „Server" = der (getestete) Mock, umhüllt mit einem Netz-Schalter: offline ⇒ die
// vier vom Dekorator genutzten Methoden werfen ApiError(0), sonst delegieren sie.
function makeBase() {
  const mock = createMockAssets()
  let offline = false
  const net = <T>(fn: () => Promise<T>): Promise<T> =>
    offline ? Promise.reject(new ApiError(0, 'net')) : fn()
  const base: AssetsApi = {
    ...mock,
    assetsByProperty: (pid) => net(() => mock.assetsByProperty(pid)),
    createAsset: (i) => net(() => mock.createAsset(i)),
    updateAssetMerge: (id, s) => net(() => mock.updateAssetMerge(id, s)),
    deleteAsset: (id, b) => net(() => mock.deleteAsset(id, b)),
  }
  return { base, setOffline: (v: boolean) => { offline = v } }
}

describe('overlayPending (rein)', () => {
  it('legt create/update/delete über die gecachte Liste', () => {
    const entries: AssetOutboxEntry[] = [
      { kind: 'create', localId: 'L1', propertyId: 'p1', input: input({ label: 'Neu' }), ts: 1 },
    ]
    const out = overlayPending([], entries, 'p1')
    expect(out.map((a) => a.label)).toEqual(['Neu'])
    expect(out[0].id).toBe('L1')
  })
})

describe('Offline-Anlagen-Outbox (ADR-0023)', () => {
  it('Offline erstellte Anlage ist sofort sichtbar und synct beim Reconnect', async () => {
    const { base, setOffline } = makeBase()
    const oa = createOfflineAssets(base, new MemoryStore())

    setOffline(true)
    const local = await oa.createAsset(input({ label: 'Funkloch-Kessel' }))
    expect(oa.getStatus().pending).toBe(1)
    expect((await oa.assetsByProperty('p1')).map((a) => a.label)).toEqual(['Funkloch-Kessel'])

    setOffline(false)
    await oa.flush()
    expect(oa.getStatus().pending).toBe(0)
    const view = await oa.assetsByProperty('p1')
    expect(view.map((a) => a.label)).toEqual(['Funkloch-Kessel'])
    expect(view[0].id).not.toBe(local.id)   // Server hat eine EIGENE Id vergeben
  })

  it('Offline erstellt UND geändert: Update wird beim Sync auf die Server-Id umgeschlüsselt', async () => {
    const { base, setOffline } = makeBase()
    const oa = createOfflineAssets(base, new MemoryStore())

    setOffline(true)
    const local = await oa.createAsset(input({ serialNumber: 'S0' }))
    await oa.updateAssetMerge(local.id, 'p1', {
      changedFields: ['serialNumber'], base: { serialNumber: 'S0' },
      patch: { serialNumber: 'S1' }, editedAt: new Date().toISOString(),
    })
    expect(oa.getStatus().pending).toBe(2)

    setOffline(false)
    await oa.flush()
    const view = await oa.assetsByProperty('p1')
    expect(view.length).toBe(1)
    expect(view[0].serialNumber).toBe('S1')   // Update griff auf der echten Server-Anlage
    expect(oa.getStatus().pending).toBe(0)
  })

  it('Offline gelöschte Anlage verschwindet und bleibt nach dem Sync weg', async () => {
    const { base, setOffline } = makeBase()
    const oa = createOfflineAssets(base, new MemoryStore())

    const a = await oa.createAsset(input({ label: 'Weg damit' }))   // online angelegt
    setOffline(true)
    await oa.deleteAsset(a.id, 'p1', a.updatedAt)
    expect(await oa.assetsByProperty('p1')).toEqual([])   // Overlay entfernt sie sofort

    setOffline(false)
    await oa.flush()
    expect(await oa.assetsByProperty('p1')).toEqual([])   // Server hat sie getombstoned
    expect(oa.getStatus().pending).toBe(0)
  })

  it('Online-Merge meldet einen zwischenzeitlichen Feldkonflikt (LWW)', async () => {
    const { base, setOffline } = makeBase()
    const oa = createOfflineAssets(base, new MemoryStore())

    const a = await oa.createAsset(input({ serialNumber: 'S0' }))
    // „Büro" ändert serverseitig dasselbe Feld S0 → S1.
    await base.updateAssetMerge(a.id, {
      changedFields: ['serialNumber'], base: { serialNumber: 'S0' },
      patch: { serialNumber: 'S1' }, editedAt: new Date().toISOString(),
    })
    // Älterer Client ändert dasselbe Feld ⇒ Konflikt, Server (neuer) gewinnt, gemeldet.
    const r = await oa.updateAssetMerge(a.id, 'p1', {
      changedFields: ['serialNumber'], base: { serialNumber: 'S0' },
      patch: { serialNumber: 'S2' }, editedAt: new Date(Date.now() - 600_000).toISOString(),
    })
    expect(r.conflicts).toContain('serialNumber')
    expect(r.asset.serialNumber).toBe('S1')
    expect(oa.getStatus().error).toMatch(/zusammengeführt/)
    setOffline(true)   // (nur zur Vollständigkeit; hier nicht mehr genutzt)
  })
})
