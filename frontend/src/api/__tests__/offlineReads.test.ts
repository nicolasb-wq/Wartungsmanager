// @vitest-environment node
// Offline-Härtung — Read-Through-Cache: online spiegeln, offline den letzten
// Stand liefern, ohne Cache offline sauber durchreichen, echte Fehler werfen.
import { describe, expect, it } from 'vitest'
import { createCachedRead } from '../offlineReads'
import { MemoryStore } from '../../lib/idb'
import { ApiError } from '../http/client'

const netErr = () => new ApiError(0, 'Netzwerkfehler – Server nicht erreichbar.')

describe('createCachedRead', () => {
  it('online: liefert Daten UND legt sie im Cache ab', async () => {
    const store = new MemoryStore()
    const read = createCachedRead('tasks', () => Promise.resolve([{ id: 'a' }]), store)
    expect(await read()).toEqual([{ id: 'a' }])
    expect(await store.get('reads', 'tasks')).toEqual([{ id: 'a' }])
  })

  it('offline nach vorherigem Laden: liefert den zwischengespeicherten Stand', async () => {
    const store = new MemoryStore()
    let online = true
    const read = createCachedRead('tasks', () => online ? Promise.resolve([{ id: 'a' }]) : Promise.reject(netErr()), store)
    await read()            // erst online cachen
    online = false
    expect(await read()).toEqual([{ id: 'a' }])   // offline aus dem Cache
  })

  it('offline OHNE Cache: reicht den Netzfehler durch', async () => {
    const store = new MemoryStore()
    const read = createCachedRead('tasks', () => Promise.reject(netErr()), store)
    await expect(read()).rejects.toBeInstanceOf(ApiError)
  })

  it('Nicht-Netz-Fehler (z. B. 500) wird NICHT vom Cache verschluckt', async () => {
    const store = new MemoryStore()
    await store.set('reads', 'tasks', [{ id: 'alt' }])
    const read = createCachedRead('tasks', () => Promise.reject(new ApiError(500, 'Serverfehler')), store)
    await expect(read()).rejects.toMatchObject({ status: 500 })
  })
})
