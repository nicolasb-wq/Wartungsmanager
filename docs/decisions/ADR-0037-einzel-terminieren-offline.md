# ADR-0037: Einzel-Terminieren per Klick — auch offline

Status: akzeptiert (2026-07-22). Schließt die in **ADR-0033** notierte Grenze
„Erst-Terminieren bleibt online" für den EINZEL-Pfad.
Bezug: `Aufgaben.tsx` (Per-Zeile-Aktion für fällige Aufgaben + Techniker offline-
lesbar). Reuse: `offlineTasks`-Outbox (ADR-0033), `cachedTechnicians` (offlineReads),
Reschedule-Endpoint (ADR-0026). Tests: `mockTasks.test.ts`,
`e2e/offline-schedule-e2e.mjs`.

## Kontext
ADR-0033 machte das UMterminieren offline-fähig, ließ aber das ERST-Terminieren
online. Für einen Ein-Personen-SHK-Betrieb ist genau das eine Lücke: im Keller eine
fällige Wartung sehen und sich selbst gleich einen Slot legen. Zwei kleine Dinge
fehlten dafür: die Aktion war nur für bereits terminierte Aufgaben sichtbar, und die
Techniker-Auswahl lud roh (offline leer).

## Entscheidung
1. **Per-Zeile-Aktion auch für fällige/verschobene Aufgaben.** Der Button erscheint
   jetzt für `due`/`postponed` (Beschriftung „Terminieren", noch ohne Slot) UND für
   bereits terminierte (Beschriftung „Umterminieren"). Beides läuft über denselben
   Editor und dieselbe `offlineTasks.reschedule`-Outbox.
2. **Kein neuer Endpoint.** Der Reschedule-Endpoint akzeptiert fällige Aufgaben
   bereits (`BulkScheduler`: `due → scheduled` ist der normale Übergang) — das war
   schon durch `TaskRescheduleTests` gedeckt. Offline ⇒ Outbox + optimistisches
   Overlay (Status wird `scheduled`); Sync + Konflikt-Nachlauf wie bei ADR-0033.
3. **Techniker-Liste offline-lesbar.** Die Aufgaben-Seite lädt die Techniker jetzt
   über `cachedTechnicians` (Read-Cache) — sonst wäre die Auswahl im Funkloch leer
   und die Terminierung nicht bedienbar.

## Begründung
- **Ein Pfad, ein Muster.** Erst- und Um-Terminieren teilen sich Editor, Endpoint und
  Outbox — keine Parallel-Implementierung, keine neue Migration, kein neues Backend.
- **Vollständige Offline-Dispo (Einzel).** Zusammen mit ADR-0033 ist der Einzel-
  Terminierungs-Pfad jetzt durchgängig offline-fähig; die Kern-Feldarbeit läuft im
  Funkloch, inkl. Konflikt-Nachlauf beim Sync.

## Konsequenzen / Grenzen
- **Batch bleibt online.** Die Mehrfach-Auswahl-Terminierung (bulk-schedule/-assign
  über das Auswahl-Panel) ist weiterhin online-only — der Einzel-Pfad deckt den
  Feld-Anwendungsfall ab; das Batch-Panel ist eine Büro-/Dispo-Massenaktion.
- **Konflikt = Verlust des Offline-Slots** (wie ADR-0033): lehnt der Server beim Sync
  ab, wird das gemeldet, die Aufgabe bleibt fällig, der Nutzer entscheidet online neu.
- **Bewiesen:** Backend `due → scheduled` via Reschedule (bestehende
  `TaskRescheduleTests`), Mock-Parität (Vitest: reschedule terminiert eine fällige
  Aufgabe), Browser-E2E `offline-schedule-e2e` (fällige Aufgabe OFFLINE terminieren →
  durabel in `taskOutbox` → Reconnect → Server `scheduled`). Gesammelte E2E-Suite jetzt
  **12 grün**.
