// Offline-Härtung (nach 1.3): Listen, die der Monteur im Feld BRAUCHT, überleben
// das Funkloch nicht nur während der Erfassung, sondern auch zur Einsicht. Ein
// dünner Read-Through-Cache legt jede erfolgreiche GET-Antwort in IndexedDB ab
// (Store 'reads') und liefert sie bei Netzfehler zurück — so bleibt die
// Aufgabenliste offline sichtbar, statt leer/fehlerhaft.
//
// Bewusst NUR Einsicht: einen NEUEN Entwurf offline zu STARTEN ist ein separates
// Inkrement (braucht Checklisten-Cache + Task-Status-Outbox). Der Aufrufer
// deaktiviert Start-Aktionen offline sichtbar.
import { useEffect, useState } from 'react'
import { ApiError } from './http/client'
import { createKvStore, type KvStore } from '../lib/idb'
import { tasksApi } from './index'

const isNetworkError = (e: unknown) => e instanceof ApiError && e.status === 0

/**
 * Read-Through-Cache: online holen + in IndexedDB spiegeln; bei NETZfehler den
 * letzten Stand liefern. Kein Cache + offline ⇒ der Netzfehler bleibt (die UI
 * zeigt „offline, noch nie geladen"). Nicht-Netz-Fehler (401/500) werfen normal.
 */
export function createCachedRead<T>(
  key: string, base: () => Promise<T>, store: KvStore = createKvStore(),
): () => Promise<T> {
  return async () => {
    try {
      const data = await base()
      // Zweitprüfung Etappe 6 (Z-33): Der Abruf hat GEKLAPPT — die Daten gehören dem
      // Aufrufer, egal ob das Spiegeln in den Offline-Cache gelingt. Vorher stand hier ein
      // ungeschütztes `await store.set(...)`: scheiterte das Schreiben (IndexedDB voll,
      // Verbindung weg, Speicher-Richtlinie des Browsers), riss es den ganzen Lesevorgang
      // mit — der Nutzer sah einen Ladefehler, OBWOHL der Server sauber geantwortet hatte.
      // Der Cache ist ein Zugewinn, keine Vorbedingung.
      try {
        await store.set('reads', key, data)
      } catch (schreibfehler) {
        console.warn(`Offline-Cache: „${key}" ließ sich nicht speichern — `
          + 'die Anzeige funktioniert, offline fehlt dieser Stand aber.', schreibfehler)
      }
      return data
    } catch (e) {
      if (!isNetworkError(e)) throw e
      // Zweitprüfung Etappe 6: Der Cache ist der RETTUNGSWEG, nicht der Hauptweg. Scheitert er
      // selbst (IndexedDB gesperrt, Verbindung vom Browser geschlossen, kein Speicherplatz),
      // wurde bisher SEIN Fehler geworfen statt des Netzfehlers — der Aufrufer konnte „offline"
      // dann nicht mehr erkennen und behandelte es als beliebigen Fehler. Ein kaputter Cache
      // darf höchstens bedeuten „kein gespeicherter Stand", nie „anderer Fehler".
      let cached: T | undefined
      try { cached = await store.get<T>('reads', key) } catch { cached = undefined }
      if (cached == null) throw e
      return cached
    }
  }
}

// Feld-relevante Listen (Stand: die „Heute"-Ansicht des Technikers).
export const cachedTaskList = createCachedRead('tasks', () => tasksApi.list())
export const cachedTechnicians = createCachedRead('technicians', () => tasksApi.technicians())

// Generischer, je-Schlüssel memoisierter Read-Through-Cache für beliebige GET-
// Abfragen (Kunden/Objekte offline einsehen). Ein Store-/Reader-Objekt je Schlüssel,
// damit wiederholte Renders nicht ständig neue IndexedDB-Verbindungen öffnen.
const readers = new Map<string, () => Promise<unknown>>()
export function cachedRead<T>(key: string, fetcher: () => Promise<T>): Promise<T> {
  let read = readers.get(key)
  if (!read) { read = createCachedRead(key, fetcher); readers.set(key, read) }
  return (read as () => Promise<T>)()
}

/** Reaktiver Online-Status (für Offline-Hinweise/-Sperren in der UI). */
export function useOnline(): boolean {
  const [online, setOnline] = useState(typeof navigator === 'undefined' ? true : navigator.onLine)
  useEffect(() => {
    const on = () => setOnline(true)
    const off = () => setOnline(false)
    window.addEventListener('online', on)
    window.addEventListener('offline', off)
    return () => { window.removeEventListener('online', on); window.removeEventListener('offline', off) }
  }, [])
  return online
}
