# ADR-0033: Umterminieren offline-fähig (Task-Outbox + Konflikt-Nachlauf)

Status: akzeptiert (2026-07-22). Hebt die Online-only-Grenze aus **ADR-0026** auf.
Bezug: `src/lib/offlineTasks.ts` (Dekorator + reine Overlay-Helfer), `src/lib/idb.ts`
(Store `taskOutbox`, DB v6), `src/api/offline.ts` (Singleton + Auto-Sync +
`useTaskSync`), `src/pages/Aufgaben.tsx` (Offline-Liste + Overlay + Sync-Banner).
Tests: `offlineTasks.test.ts` (Vitest), `e2e/offline-reschedule-e2e.mjs`.

## Kontext
ADR-0026 hatte das Umterminieren bewusst online-only gelassen („Dispo ist
Bürotätigkeit"). In einem Ein-Personen-SHK-Betrieb macht dieselbe Person Büro UND
Feld — und terminiert aus dem Transporter (Funkloch) um. Zudem war die Aufgaben-
Seite die EINZIGE Kernliste, die offline leer lief: sie las über `tasksApi.list`
(kein Cache, kein `networkMode`), während Heute/Kundenakte längst offline-lesbar sind.

## Entscheidung
1. **Aufgaben-Liste offline-lesbar.** Die Seite lädt jetzt über `cachedTaskList`
   (Read-Through-Cache, Store `reads`) mit `networkMode: 'always'` — samt Offline-
   Hinweis. So ist im Funkloch überhaupt etwas zum Umterminieren da.
2. **Reschedule-Outbox.** Ein Dekorator `createOfflineTasks(tasksApi)` mit EIGENEM
   Store `taskOutbox`. Offline wird die Umterminierung als Eintrag
   `reschedule:<taskId>` abgelegt (**LWW je Aufgabe** — mehrfaches Umterminieren vor
   dem Sync behält nur den letzten Stand) und optimistisch als Erfolg zurückgegeben;
   ein `overlay()` legt die ausstehenden Slots über die gecachte Liste, die Zeile
   zeigt „⏳ wird synchronisiert".
3. **Konflikt-Nachlauf.** Anders als online (sofortiger Konflikt-Report) kann der
   Server die Umterminierung erst beim Sync ablehnen (Terminkonflikt beim Techniker,
   DB-Netz 017). `doFlush` spielt jeden Eintrag über den echten Endpoint: Erfolg ODER
   fachliche Ablehnung sind „durch" (Eintrag verlässt die Outbox); eine Ablehnung
   wird als `SyncStatus.error` gemeldet und im Aufgaben-Banner angezeigt.
4. **App-weiter Auto-Sync.** `startProtocolAutoSync` flusht die Task-Outbox jetzt
   mit (online-Event + 15-s-Intervall) — wie Protokolle/Anlagen.

## Begründung
- **Ein Muster, drei Outboxen.** `offlineTasks` spiegelt `offlineAssets`/
  `offlineProtocol` (SyncStatus, subscribe/getStatus, serialisierte Flush-Kette) —
  keine neue Sync-Philosophie, nur eine dritte Instanz.
- **Optimistisch + ehrlicher Nachlauf.** Offline kann kein Konflikt-Report entstehen;
  statt das zu verschweigen, meldet der Sync einen abgelehnten Umtermin sichtbar
  zurück, statt ihn still zu verschlucken.
- **LWW je Aufgabe** ist die richtige Semantik: der zuletzt gewünschte Slot gewinnt;
  Zwischenstände sind bedeutungslos.

## Konsequenzen / Grenzen
- **Kein Offline-Erst-Terminieren.** Umterminiert wird nur, was schon einen Slot hat
  (die „Umterminieren"-Aktion erscheint nur bei terminierten Aufgaben). Das
  Erst-Terminieren einer fälligen Aufgabe (bulk-schedule/assign) bleibt online —
  bewusst kleiner Schnitt; erweiterbar mit demselben Outbox-Muster.
- **Konflikt = Verlust des Offline-Umtermins.** Lehnt der Server beim Sync ab, ist
  der gewünschte Slot weg (der alte bleibt) und der Nutzer wird informiert — er
  entscheidet online neu. Ein automatischer Ausweich-Slot wäre Over-Engineering.
- **Bewiesen:** Vitest (Overlay/LWW/Sync/Konflikt) + Browser-E2E
  `offline-reschedule-e2e` (offline umterminieren → durabel in `taskOutbox` →
  Reconnect → Server hat den neuen Slot → Outbox leer).
