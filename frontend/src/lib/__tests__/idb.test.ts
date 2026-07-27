// Zweitprüfung Etappe 6 — Belastbarkeit der IndexedDB-Ablage.
//
// Warum es diese Tests gibt: der Offline-Lesecache legt JE LESER eine eigene Store-Instanz an.
// Solange eine Instanz ihre Verbindung nur EINMAL öffnete, machte ein einziger Fehlschlag sie
// für den Rest der Sitzung unbrauchbar — und im Feld äußert sich das als „diese Aufgabe wurde
// offline noch nie geöffnet", obwohl die Vorlage im Cache liegt.
//
// jsdom bringt kein IndexedDB mit und `fake-indexeddb` ist bewusst keine Abhängigkeit dieses
// Projekts. Deshalb hier eine winzige Attrappe, die genau die drei Wege nachstellt, die in
// echten Browsern vorkommen: Öffnen scheitert, Öffnen ist blockiert, Verbindung wird
// nachträglich geschlossen.
import { describe, expect, it, afterEach } from 'vitest'
import { MemoryStore, clearAllOfflineData, createKvStore } from '../idb'

type Handler = (() => void) | null

class FakeRequest {
  result: unknown = undefined
  error: unknown = null
  onsuccess: Handler = null
  onerror: Handler = null
  onupgradeneeded: Handler = null
  onblocked: Handler = null
}

/** Ein Request, der im nächsten Microtask mit `wert` erfolgreich wird. */
function erfolg(wert: () => unknown): FakeRequest {
  const r = new FakeRequest()
  queueMicrotask(() => { r.result = wert(); r.onsuccess?.() })
  return r
}

/** Die „Platte": überlebt das Schließen und Neuöffnen von Verbindungen. */
type Platte = Map<string, Map<string, unknown>>

class FakeDb {
  onclose: Handler = null
  onversionchange: Handler = null
  private zu = false
  private platte: Platte
  constructor(platte: Platte) { this.platte = platte }
  readonly objectStoreNames = {
    contains: (n: string) => this.platte.has(n),
  }
  createObjectStore(n: string) { this.platte.set(n, new Map()) }
  close() { this.zu = true }
  /** Wie im Browser: auf einer geschlossenen Verbindung wirft `transaction` SYNCHRON. */
  transaction(store: string) {
    if (this.zu) throw new Error('InvalidStateError: Verbindung ist geschlossen')
    const b = this.platte.get(store)
    if (!b) throw new Error(`NotFoundError: ${store}`)
    return {
      objectStore: () => ({
        get: (k: string) => erfolg(() => b.get(k)),
        getAll: () => erfolg(() => [...b.values()]),
        put: (v: unknown, k: string) => erfolg(() => { b.set(k, v); return undefined }),
        delete: (k: string) => erfolg(() => { b.delete(k); return undefined }),
      }),
    }
  }
}

class FakeIndexedDb {
  /** Was der jeweils nächste open()-Aufruf tun soll; leer ⇒ 'ok'. */
  plan: Array<'ok' | 'error' | 'blocked'> = []
  readonly platte: Platte = new Map()
  /** Die zuletzt ausgelieferte Verbindung — damit der Test sie schließen kann. */
  letzte: FakeDb | null = null
  oeffnungen = 0

  open(): FakeRequest {
    const r = new FakeRequest()
    const was = this.plan.shift() ?? 'ok'
    this.oeffnungen++
    queueMicrotask(() => {
      if (was === 'error') { r.error = new Error('open fehlgeschlagen'); r.onerror?.(); return }
      if (was === 'blocked') { r.onblocked?.(); return }
      const db = new FakeDb(this.platte)
      this.letzte = db
      r.result = db
      if (this.platte.size === 0) r.onupgradeneeded?.()
      r.onsuccess?.()
    })
    return r
  }
}

function attrappeSetzen(): FakeIndexedDb {
  const fake = new FakeIndexedDb()
  ;(globalThis as unknown as { indexedDB: unknown }).indexedDB = fake
  return fake
}

afterEach(() => {
  delete (globalThis as unknown as { indexedDB?: unknown }).indexedDB
})

describe('IdbStore', () => {
  it('legt beim ersten Zugriff die Stores an und liest zurück, was geschrieben wurde', async () => {
    attrappeSetzen()
    const store = createKvStore()
    await store.set('reads', 'checklist:1', [{ position: 1 }])
    expect(await store.get('reads', 'checklist:1')).toEqual([{ position: 1 }])
    expect(await store.all('reads')).toEqual([[{ position: 1 }]])
    await store.delete('reads', 'checklist:1')
    expect(await store.get('reads', 'checklist:1')).toBeUndefined()
  })

  it('bleibt nach einem gescheiterten Öffnen NICHT dauerhaft tot', async () => {
    const fake = attrappeSetzen()
    // Beide Versuche des ersten Aufrufs scheitern (Öffnen + der eine Neuversuch).
    fake.plan = ['error', 'error']
    const store = createKvStore()
    await expect(store.get('reads', 'x')).rejects.toBeTruthy()

    // Entscheidend: der NÄCHSTE Zugriff öffnet neu und funktioniert. Vorher wurde das
    // abgelehnte Promise behalten und jeder weitere Zugriff scheiterte sofort mit.
    await store.set('reads', 'x', 42)
    expect(await store.get('reads', 'x')).toBe(42)
  })

  it('hängt nicht ewig, wenn das Öffnen blockiert ist — gibt nach der Gnadenfrist auf', async () => {
    // Z-31: „blockiert" heißt im Betrieb meist, dass ein zweiter Tab mit der alten
    // App-Version das Schema-Upgrade festhält. Der bricht meist gleich weg, deshalb wartet
    // openDb() kurz, statt sofort abzulehnen. Geprüft wird also NICHT „scheitert sofort",
    // sondern „scheitert überhaupt" — ein Hänger wäre der eigentliche Fehler.
    const fake = attrappeSetzen()
    fake.plan = ['blocked', 'blocked']
    const store = createKvStore()
    const bremse = new Promise((res) => setTimeout(() => res('HÄNGER'), 8000))
    const ergebnis = await Promise.race([
      store.get('reads', 'x').then(() => 'aufgelöst', () => 'abgelehnt'),
      bremse,
    ])
    expect(ergebnis).toBe('abgelehnt')
  }, 15000)

  it('öffnet neu, wenn der Browser die Verbindung geschlossen hat — ohne Datenverlust', async () => {
    const fake = attrappeSetzen()
    const store = createKvStore()
    await store.set('reads', 'checklist:7', ['punkt'])
    const vorher = fake.oeffnungen

    // Browser schließt die Verbindung (Speicherdruck, versionchange, Storage-Bereinigung).
    fake.letzte!.close()

    expect(await store.get('reads', 'checklist:7')).toEqual(['punkt'])
    expect(fake.oeffnungen).toBe(vorher + 1)
  })
})

// Tenant-Isolation (Frontend-Audit v4, KRITISCH): beim Identitätswechsel müssen ALLE
// Offline-Daten der Vorsitzung verschwinden (Read-Caches, Entwürfe, Fotos, Outboxen);
// nur der extern verwaltete 'session'-Store (Token DIESER Anmeldung) darf bleiben.
describe('clearAllOfflineData', () => {
  async function seed(store: MemoryStore) {
    await store.set('reads', 'me', { role: 'admin', orgName: 'Betrieb A' })
    await store.set('reads', 'tasks', [{ id: 't1' }])
    await store.set('assets', 'obj:1', [{ id: 'a1' }])
    await store.set('protocols', 'p1', { draft: true })
    await store.set('photos', 'ph1', { blob: 'x' })
    await store.set('outbox', 'o1', { op: 'complete' })
    await store.set('assetOutbox', 'ao1', { op: 'create' })
    await store.set('taskOutbox', 'to1', { op: 'reschedule' })
    await store.set('session', 'wm.session.web', { access: 'neuer-token' })
  }

  it('verwirft alle Vorsitzungs-Stores, behält aber die aktuelle Session', async () => {
    const store = new MemoryStore()
    await seed(store)
    await clearAllOfflineData({ store, keep: ['session'] })
    for (const s of ['reads', 'assets', 'protocols', 'photos', 'outbox', 'assetOutbox', 'taskOutbox']) {
      expect(await store.all(s), `${s} muss leer sein`).toEqual([])
    }
    expect(await store.get('session', 'wm.session.web')).toEqual({ access: 'neuer-token' })
  })

  it('leert ohne keep wirklich alles (voller Wipe)', async () => {
    const store = new MemoryStore()
    await seed(store)
    await clearAllOfflineData({ store })
    expect(await store.all('session')).toEqual([])
    expect(await store.all('reads')).toEqual([])
  })
})
