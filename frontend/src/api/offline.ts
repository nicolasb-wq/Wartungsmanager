// Stufe-1.3 — App-weiter Offline-Sync für Protokolle.
// Ein Singleton-Dekorator über protocolsApi (real ODER mock — im Mock/Dev ist das
// Netz nie weg, also transparent). Nur die Protokoll-Erfassung nutzt ihn; Start/
// findDraft bleiben online (Heute/Aufgaben).
import { useEffect, useState } from 'react'
import { assetsApi, protocolsApi, tasksApi } from './index'
import { createCachedRead, useOnline } from './offlineReads'
import { createKvStore } from '../lib/idb'
import { createOfflineProtocols, type SyncStatus } from '../lib/offlineProtocol'
import { createOfflineAssets } from '../lib/offlineAssets'
import { createOfflineTasks } from '../lib/offlineTasks'
import type { ChecklistItemTemplate } from './types'

export const offlineProtocols = createOfflineProtocols(protocolsApi)

// ADR-0023: Anlagen-Stammdaten offline schreibbar. Dekorator über assetsApi (real
// ODER mock — im Mock ist das Netz nie weg, also transparent). Eigene Outbox.
export const offlineAssets = createOfflineAssets(assetsApi)

// ADR-0033: Umterminieren offline-fähig. Dekorator über tasksApi mit eigener
// Task-Outbox; Konflikt-Nachlauf beim Sync.
export const offlineTasks = createOfflineTasks(tasksApi)

// Offline-Start: die Checklisten-Vorlage je Aufgabe online spiegeln (IndexedDB
// 'reads'), damit offline ein Protokoll-Gerüst gebaut werden kann. Ein Reader je
// Aufgabe (memoisiert), gleiche Read-Through-Semantik wie die übrigen Listen.
const checklistReaders = new Map<string, () => Promise<ChecklistItemTemplate[]>>()
export function getCachedChecklist(taskId: string): Promise<ChecklistItemTemplate[]> {
  let read = checklistReaders.get(taskId)
  if (!read) {
    read = createCachedRead(`checklist:${taskId}`, () => protocolsApi.getChecklist(taskId))
    checklistReaders.set(taskId, read)
  }
  return read()
}

// Zweitprüfung Etappe 6 (Z-29): NUR den Cache lesen, ohne jeden Netzversuch.
//
// Warum das nötig ist: `getCachedChecklist` zieht den Cache ausschließlich dann, wenn der
// Abruf mit ApiError(0) — also einem echten Netzfehler — gescheitert ist. Jede andere
// Ursache (Speicherfehler, unerwartete Antwort, was auch immer) reicht sie durch, und der
// Aufrufer stand ohne Vorlage da, OBWOHL eine im Cache lag. Für die Frage „kann der Monteur
// hier offline starten?" ist aber nur eines wichtig: liegt eine Vorlage vor. Warum der
// Abruf scheiterte, ändert daran nichts.
const checklistCache = createKvStore()
export async function gecachteCheckliste(taskId: string): Promise<ChecklistItemTemplate[]> {
  try {
    return (await checklistCache.get<ChecklistItemTemplate[]>('reads', `checklist:${taskId}`)) ?? []
  } catch {
    return []   // kein Cache lesbar ⇒ keine Vorlage; der Aufrufer meldet das sauber
  }
}

// Sicherheit (Tenant-Isolation): Während eines Sitzungswechsels (Login/Logout/
// abgelaufene Sitzung) darf der app-weite Auto-Sync KEINE Outbox leeren. Sonst
// könnten in dem kurzen Fenster zwischen „neuer Token gesetzt" und „Identität
// geprüft/verworfen" die ausstehenden Schreibvorgänge der VORIGEN Sitzung unter
// der NEUEN Anmeldung an den Server gehen (Fremd-Betrieb). Der AuthContext hält
// den Sync an, bis die Identität feststeht (und verwirft bei Wechsel die Outbox).
let syncPaused = false
export function pauseOfflineSync(): void { syncPaused = true }
export function resumeOfflineSync(): void { syncPaused = false }

let started = false
/** Bei Reconnect + periodisch ausstehende Änderungen synchronisieren — app-weit,
 *  auch wenn der Nutzer die Protokoll-Seite verlassen hat. Deckt Protokolle UND
 *  Anlagen-Stammdaten (ADR-0023) ab. */
export function startProtocolAutoSync(): void {
  if (started || typeof window === 'undefined') return
  started = true
  const flushAll = () => {
    if (syncPaused) return
    void offlineProtocols.flush(); void offlineAssets.flush(); void offlineTasks.flush()
  }
  window.addEventListener('online', flushAll)
  window.setInterval(() => {
    if (syncPaused) return
    if (offlineProtocols.getStatus().pending > 0) void offlineProtocols.flush()
    if (offlineAssets.getStatus().pending > 0) void offlineAssets.flush()
    if (offlineTasks.getStatus().pending > 0) void offlineTasks.flush()
  }, 15_000)
  flushAll()
}

/** React-Hook auf den Sync-Status (online / offene Änderungen / Fehler). */
export function useProtocolSync(): SyncStatus {
  const [status, setStatus] = useState<SyncStatus>(() => offlineProtocols.getStatus())
  useEffect(() => offlineProtocols.subscribe(setStatus), [])
  return status
}

/** React-Hook auf den Anlagen-Sync-Status (ADR-0023). */
export function useAssetSync(): SyncStatus {
  const [status, setStatus] = useState<SyncStatus>(() => offlineAssets.getStatus())
  useEffect(() => offlineAssets.subscribe(setStatus), [])
  return status
}

/** React-Hook auf den Task-Sync-Status (Umterminieren offline, ADR-0033). */
export function useTaskSync(): SyncStatus {
  const [status, setStatus] = useState<SyncStatus>(() => offlineTasks.getStatus())
  useEffect(() => offlineTasks.subscribe(setStatus), [])
  return status
}

/** Reiner Text für den globalen Shell-Indikator (ADR-0039) — unit-getestet.
 *  null ⇒ online und nichts ausstehend ⇒ Indikator ausblenden. */
export function offlineStatusText(online: boolean, pending: number): string | null {
  const aend = (n: number) => `${n} Änderung${n === 1 ? '' : 'en'}`
  if (!online)
    return pending > 0
      ? `Offline — ${aend(pending)} ${pending === 1 ? 'wartet' : 'warten'} auf Verbindung`
      : 'Offline — zwischengespeicherter Stand'
  if (pending > 0) return `${aend(pending)} ${pending === 1 ? 'wird' : 'werden'} synchronisiert …`
  return null
}

/** Aggregierter Offline-/Sync-Zustand über ALLE Outboxen (Protokolle + Anlagen +
 *  Tasks) für den app-weiten Shell-Indikator. */
export function useOfflineStatus(): { online: boolean; pending: number; text: string | null } {
  const online = useOnline()
  const pending = useProtocolSync().pending + useAssetSync().pending + useTaskSync().pending
  return { online, pending, text: offlineStatusText(online, pending) }
}
