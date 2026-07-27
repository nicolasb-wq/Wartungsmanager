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
  /** Alle Einträge eines Stores entfernen (für das Verwerfen beim Identitätswechsel). */
  clear(store: string): Promise<void>
}

/** Read-Cache-Stores (reine Server-Datenspiegel) — beim Sitzungsende gefahrlos zu leeren. */
export const READ_CACHE_STORES = ['reads', 'assets'] as const

const DB_NAME = 'wm-offline'
const DB_VERSION = 6   // v6: 'taskOutbox' (ausstehende Umterminierungen, ADR-0033)
const STORES =
  ['protocols', 'outbox', 'reads', 'photos', 'assets', 'assetOutbox', 'session', 'taskOutbox'] as const

function openDb(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const req = indexedDB.open(DB_NAME, DB_VERSION)
    req.onupgradeneeded = () => {
      const db = req.result
      for (const s of STORES) if (!db.objectStoreNames.contains(s)) db.createObjectStore(s)
    }
    req.onsuccess = () => resolve(req.result)
    req.onerror = () => reject(req.error)
    // 'blocked' feuert, wenn eine ÄLTERE Verbindung das Schema-Upgrade festhält — im Betrieb
    // typischerweise ein zweiter, noch offener Tab mit der vorherigen App-Version nach einem
    // Deploy. Ohne diesen Zweig bliebe das Promise EWIG hängen (weder success noch error), und
    // mit ihm jeder Aufrufer, der auf den Cache wartet.
    //
    // Sofort abzulehnen wäre aber genauso falsch: die blockierende Verbindung verschwindet
    // meist von selbst (der andere Tab wird geschlossen oder gibt die Verbindung frei), und
    // dann feuert `onsuccess` doch noch. Deshalb eine kurze Gnadenfrist — danach aufgeben,
    // damit der Aufrufer reagieren kann. Der nächste Zugriff öffnet ohnehin neu (IdbStore.db()).
    req.onblocked = () => {
      setTimeout(() => reject(new Error('IndexedDB blockiert: ältere Verbindung offen')), 3000)
    }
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

// Zweitprüfung Etappe 6: Die Verbindung wurde früher EINMAL im Feld-Initialisierer geöffnet
// (`private dbp = openDb()`) und das Promise für die Lebensdauer der Instanz behalten. Damit war
// jede gescheiterte Öffnung ENDGÜLTIG: das abgelehnte Promise blieb liegen, und jeder spätere
// get/set/delete auf dieser Instanz scheiterte sofort wieder — für den Rest der Sitzung, ohne
// dass ein Neuversuch je stattgefunden hätte. Genauso bei einer Verbindung, die der Browser
// nachträglich schließt (Speicherdruck, `versionchange`, Storage-Bereinigung): die Instanz war
// tot, obwohl ein einfaches Neuöffnen genügt hätte.
//
// Das trifft genau die Stelle, an der es weh tut: `createCachedRead` legt sich JE LESER eine
// eigene Store-Instanz an, und ihr Cache-Lesepfad läuft nur im Netzfehler-Zweig. Eine kaputte
// Verbindung äußert sich dort nicht als „Cache leer", sondern reißt den ganzen Aufruf mit —
// und der Monteur im Funkloch sieht „offline noch nie geöffnet", obwohl die Vorlage da ist.
class IdbStore implements KvStore {
  private dbp: Promise<IDBDatabase> | null = null

  /** Offene Verbindung oder eine neue. Ein Fehlschlag wird NICHT dauerhaft gemerkt. */
  private db(): Promise<IDBDatabase> {
    const vorhanden = this.dbp
    if (vorhanden) return vorhanden
    const p = openDb()
    this.dbp = p
    p.then(
      (db) => {
        // Schließt der Browser die Verbindung von sich aus, Merker fallen lassen.
        db.onclose = () => this.verwerfen(p)
        db.onversionchange = () => { db.close(); this.verwerfen(p) }
      },
      () => this.verwerfen(p),
    )
    return p
  }

  private verwerfen(p: Promise<IDBDatabase>) { if (this.dbp === p) this.dbp = null }

  /** Eine Transaktion, und bei unbrauchbarer Verbindung genau EIN Neuversuch mit frischer.
   *  Alle vier Operationen sind für denselben Schlüssel wiederholbar (get/getAll lesen nur,
   *  put/delete sind idempotent), deshalb ist der Neuversuch gefahrlos. */
  private async run<T>(store: string, mode: IDBTransactionMode,
    fn: (s: IDBObjectStore) => IDBRequest): Promise<T> {
    const p = this.db()
    try {
      return await tx<T>(await p, store, mode, fn)
    } catch {
      this.verwerfen(p)
      return tx<T>(await this.db(), store, mode, fn)
    }
  }

  get<T>(store: string, key: string) {
    return this.run<T | undefined>(store, 'readonly', (s) => s.get(key))
  }
  async set(store: string, key: string, value: unknown) {
    await this.run(store, 'readwrite', (s) => s.put(value, key))
  }
  async delete(store: string, key: string) {
    await this.run(store, 'readwrite', (s) => s.delete(key))
  }
  all<T>(store: string) {
    return this.run<T[]>(store, 'readonly', (s) => s.getAll())
  }
  async clear(store: string) {
    await this.run(store, 'readwrite', (s) => s.clear())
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
  async clear(store: string) { this.bucket(store).clear() }
}

export function createKvStore(): KvStore {
  return typeof indexedDB !== 'undefined' ? new IdbStore() : new MemoryStore()
}

/**
 * Leert ALLE Offline-Stores (Read-Caches, Protokoll-Entwürfe, Fotos, Outboxen,
 * Sitzungs-Cache) in EINER Transaktion. Wird beim Identitätswechsel aufgerufen:
 * meldet sich ein ANDERER Nutzer/Betrieb am selben Gerät an, dürfen weder die
 * zwischengespeicherten Listen (Kunden/Aufgaben/Rolle) noch offene Entwürfe der
 * Vorsitzung sichtbar bleiben oder unter der neuen Sitzung synchronisiert werden
 * (Regel „Nach Mandantenwechsel offene Entwürfe verwerfen", CLAUDE.md).
 *
 * Fehler werden bewusst geschluckt: ein nicht löschbarer Cache darf den Login
 * NICHT blockieren. Ohne IndexedDB (Tests/SSR) ist es ein No-op.
 */
export async function clearAllOfflineData(
  opts: { keep?: readonly string[]; store?: KvStore } = {},
): Promise<void> {
  const keep = new Set(opts.keep ?? [])
  const targets = STORES.filter((s) => !keep.has(s))
  const store = opts.store ?? createKvStore()
  for (const s of targets) {
    try { await store.clear(s) }
    catch { /* einzelner Store nicht löschbar ⇒ Login trotzdem zulassen */ }
  }
}
