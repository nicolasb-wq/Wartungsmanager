// Stufe-1.3 — App-weiter Offline-Sync für Protokolle.
// Ein Singleton-Dekorator über protocolsApi (real ODER mock — im Mock/Dev ist das
// Netz nie weg, also transparent). Nur die Protokoll-Erfassung nutzt ihn; Start/
// findDraft bleiben online (Heute/Aufgaben).
import { useEffect, useState } from 'react'
import { assetsApi, protocolsApi, tasksApi } from './index'
import { createCachedRead } from './offlineReads'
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

let started = false
/** Bei Reconnect + periodisch ausstehende Änderungen synchronisieren — app-weit,
 *  auch wenn der Nutzer die Protokoll-Seite verlassen hat. Deckt Protokolle UND
 *  Anlagen-Stammdaten (ADR-0023) ab. */
export function startProtocolAutoSync(): void {
  if (started || typeof window === 'undefined') return
  started = true
  const flushAll = () => {
    void offlineProtocols.flush(); void offlineAssets.flush(); void offlineTasks.flush()
  }
  window.addEventListener('online', flushAll)
  window.setInterval(() => {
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
