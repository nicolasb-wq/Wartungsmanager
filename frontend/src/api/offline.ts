// Stufe-1.3 — App-weiter Offline-Sync für Protokolle.
// Ein Singleton-Dekorator über protocolsApi (real ODER mock — im Mock/Dev ist das
// Netz nie weg, also transparent). Nur die Protokoll-Erfassung nutzt ihn; Start/
// findDraft bleiben online (Heute/Aufgaben).
import { useEffect, useState } from 'react'
import { protocolsApi } from './index'
import { createCachedRead } from './offlineReads'
import { createOfflineProtocols, type SyncStatus } from '../lib/offlineProtocol'
import type { ChecklistItemTemplate } from './types'

export const offlineProtocols = createOfflineProtocols(protocolsApi)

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
 *  auch wenn der Nutzer die Protokoll-Seite verlassen hat. */
export function startProtocolAutoSync(): void {
  if (started || typeof window === 'undefined') return
  started = true
  window.addEventListener('online', () => { void offlineProtocols.flush() })
  window.setInterval(() => {
    if (offlineProtocols.getStatus().pending > 0) void offlineProtocols.flush()
  }, 15_000)
  void offlineProtocols.flush()
}

/** React-Hook auf den Sync-Status (online / offene Änderungen / Fehler). */
export function useProtocolSync(): SyncStatus {
  const [status, setStatus] = useState<SyncStatus>(() => offlineProtocols.getStatus())
  useEffect(() => offlineProtocols.subscribe(setStatus), [])
  return status
}
