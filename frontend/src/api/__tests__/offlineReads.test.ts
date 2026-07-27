// @vitest-environment node
// Offline-Härtung — Read-Through-Cache: online spiegeln, offline den letzten
// Stand liefern, ohne Cache offline sauber durchreichen, echte Fehler werfen.
import { describe, expect, it, vi } from 'vitest'
import { cachedRead, createCachedRead } from '../offlineReads'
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

  // Zweitprüfung Etappe 6: Ein kaputter Cache darf höchstens „kein gespeicherter Stand"
  // bedeuten. Vorher überdeckte SEIN Fehler den Netzfehler — der Aufrufer konnte „offline"
  // dann nicht mehr erkennen (in der „Heute"-Ansicht der Unterschied zwischen der Meldung
  // „offline noch nie geöffnet" und einem beliebigen „Start fehlgeschlagen").
  it('scheiternder Cache-Zugriff überdeckt den Netzfehler NICHT', async () => {
    const kaputt = {
      ...new MemoryStore(),
      get: () => Promise.reject(new Error('InvalidStateError: Verbindung ist geschlossen')),
      set: () => Promise.resolve(),
      delete: () => Promise.resolve(),
      all: () => Promise.resolve([]),
      clear: () => Promise.resolve(),
    }
    const read = createCachedRead('tasks', () => Promise.reject(netErr()), kaputt)
    await expect(read()).rejects.toBeInstanceOf(ApiError)
    await expect(read()).rejects.toMatchObject({ status: 0 })
  })
})

describe('cachedRead (generisch, je Schlüssel memoisiert)', () => {
  it('liefert Daten und cacht sie (echte IndexedDB-Semantik via Memory-Fallback)', async () => {
    // Ohne globales indexedDB nutzt createKvStore den MemoryStore ⇒ der Cache lebt
    // prozessweit je Schlüssel. Zwei Schlüssel stören sich nicht.
    const a = await cachedRead('kunde:1', () => Promise.resolve({ id: '1', name: 'A' }))
    const b = await cachedRead('kunde:2', () => Promise.resolve({ id: '2', name: 'B' }))
    expect(a).toEqual({ id: '1', name: 'A' })
    expect(b).toEqual({ id: '2', name: 'B' })
    // Zweiter Aufruf desselben Schlüssels offline (Fetcher wirft Netzfehler) ⇒ Cache.
    const again = await cachedRead('kunde:1', () => Promise.reject(netErr()))
    expect(again).toEqual({ id: '1', name: 'A' })
  })
})

describe('createCachedRead — Schreibfehler des Caches (Z-33)', () => {
  it('ein gescheitertes Speichern darf den ERFOLGREICHEN Abruf nicht kippen', async () => {
    // Der Server hat sauber geantwortet. Ob das Spiegeln in den Offline-Cache klappt
    // (IndexedDB voll, Verbindung weg, Speicher-Richtlinie), geht den Aufrufer nichts an —
    // vorher sah der Nutzer einen Ladefehler, obwohl die Daten längst da waren.
    const kaputt = {
      ...new MemoryStore(),
      get: () => Promise.resolve(undefined),
      set: () => Promise.reject(new Error('QuotaExceededError')),
      delete: () => Promise.resolve(),
      all: () => Promise.resolve([]),
      clear: () => Promise.resolve(),
    }
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    const read = createCachedRead('tasks', () => Promise.resolve([{ id: 'a' }]), kaputt)

    expect(await read()).toEqual([{ id: 'a' }])   // Daten kommen an
    expect(warn).toHaveBeenCalled()               // …und der Fehlschlag bleibt sichtbar
    warn.mockRestore()
  })
})
