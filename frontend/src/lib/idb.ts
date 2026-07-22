// Stufe-1.3 (Offline): winziger Promise-Key-Value-Store über IndexedDB.
// Bewusst KEINE Bibliothek (Projekt-Minimalismus). Fällt ohne IndexedDB (Tests/
// SSR) auf eine In-Memory-Map zurück, damit nichts hart abbricht.
//
// Stores: 'protocols' (der lokale Protokoll-Entwurf je Id), 'outbox' (ausstehende
// Server-Schreibvorgänge) und 'reads' (zwischengespeicherte GET-Listen für die
// Offline-Einsicht, Stufe-2-Härtung). ADR-0023: 'assets' (gecachte Anlagenlisten
// je Objekt) + 'assetOutbox' (ausstehende Anlagen-Schreibvorgänge — bewusst SEPARAT
// von 'outbox', dessen Flush protokoll-spezifisch ist). Alle sind key→JSON-Ablagen.

export interface KvStore {
  get<T>(store: string, key: string): Promise<T | undefined>
  set(store: string, key: string, value: unknown): Promise<void>
  delete(store: string, key: string): Promise<void>
  all<T>(store: string): Promise<T[]>
}

const DB_NAME = 'wm-offline'
const DB_VERSION = 5   // v5: 'session' (persistierter Access-Token fürs Web-Offline-Reload, ADR-0024)
const STORES = ['protocols', 'outbox', 'reads', 'photos', 'assets', 'assetOutbox', 'session'] as const

function openDb(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const req = indexedDB.open(DB_NAME, DB_VERSION)
    req.onupgradeneeded = () => {
      const db = req.result
      for (const s of STORES) if (!db.objectStoreNames.contains(s)) db.createObjectStore(s)
    }
    req.onsuccess = () => resolve(req.result)
    req.onerror = () => reject(req.error)
  })
}

function tx<T>(db: IDBDatabase, store: string, mode: IDBTransactionMode,
  fn: (s: IDBObjectStore) => IDBRequest): Promise<T> {
  return new Promise((resolve, reject) => {
    const t = db.transaction(store, mode)
    const req = fn(t.objectStore(store))
    req.onsuccess = () => resolve(req.result as T)
    req.onerror = () => reject(req.error)
  })
}

class IdbStore implements KvStore {
  private dbp = openDb()
  async get<T>(store: string, key: string) {
    return tx<T>(await this.dbp, store, 'readonly', (s) => s.get(key))
  }
  async set(store: string, key: string, value: unknown) {
    await tx(await this.dbp, store, 'readwrite', (s) => s.put(value, key))
  }
  async delete(store: string, key: string) {
    await tx(await this.dbp, store, 'readwrite', (s) => s.delete(key))
  }
  async all<T>(store: string) {
    return tx<T[]>(await this.dbp, store, 'readonly', (s) => s.getAll())
  }
}

/** In-Memory-Ersatz (Tests/kein IndexedDB) — gleiche Semantik, ohne Persistenz. */
export class MemoryStore implements KvStore {
  private m = new Map<string, Map<string, unknown>>()
  private bucket(store: string) {
    let b = this.m.get(store)
    if (!b) { b = new Map(); this.m.set(store, b) }
    return b
  }
  async get<T>(store: string, key: string) { return this.bucket(store).get(key) as T | undefined }
  async set(store: string, key: string, value: unknown) { this.bucket(store).set(key, value) }
  async delete(store: string, key: string) { this.bucket(store).delete(key) }
  async all<T>(store: string) { return [...this.bucket(store).values()] as T[] }
}

export function createKvStore(): KvStore {
  return typeof indexedDB !== 'undefined' ? new IdbStore() : new MemoryStore()
}
