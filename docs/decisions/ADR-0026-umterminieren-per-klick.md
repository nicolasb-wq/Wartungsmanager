# ADR-0026: Umterminieren per Klick (Einzelaufgabe)

Status: akzeptiert (2026-07-22, Nutzerentscheidung „Datum/Zeit + Techniker
wechselbar, Konflikt blockiert hart").
Bezug: nutzt den bestehenden `BulkSchedulingService`/`BulkScheduler` (AP 5.2/5.3,
Migration 017) wieder. Dateien: `TaskEndpoints.cs` (`POST /tasks/{id}/reschedule`),
`TaskDtos.cs` (`RescheduleRequest`), Frontend `types.ts`/`httpApis.ts`/`mockTasks.ts`,
`pages/Aufgaben.tsx` (Inline-Editor je Zeile). Tests: `TaskRescheduleTests.cs`,
`mockTasks.test.ts`.

## Kontext
Eine bereits terminierte Aufgabe (Slot + Techniker) muss sich schnell verschieben
lassen — ohne den Umweg über die Mehrfachauswahl der Batch-Terminierung. Die
Domäne kann das bereits: `ScheduleConflicts.FindConflicts` schließt den EIGENEN
Slot der Aufgabe aus (`e.TaskId == requested.TaskId ⇒ continue`), und der
`BulkScheduler` behandelt `Scheduled → Scheduled` bewusst als Attribut-Update statt
als (unerlaubten) Selbstübergang. Es fehlte nur ein schlanker Einzel-Einstieg + UI.

## Entscheidung
1. **Backend — dünner Einzel-Endpoint statt neuer Logik.**
   `POST /tasks/{id}/reschedule` (office-gated, ADR-0014) nimmt
   `{ technicianId, start, end }` und ruft denselben `BulkSchedulingService` mit
   genau EINER Position auf (`overrideConflicts: false`). Rückgabe ist ein einzelner
   Outcome (`BulkOutcomeDto`: success / error / conflicts) — kein Report-Array.
   Kein neues Domänenmodell, keine Migration: die Umterminierung ist ein Update von
   `scheduled_start`/`scheduled_end`/`assigned_user_id` auf der bestehenden Aufgabe.
2. **Techniker wechselbar.** Der Zieltechniker ist Teil des Requests; ein Wechsel
   „an Kollegen abgeben + neuer Slot" geschieht in einem Schritt.
3. **Konflikt blockiert hart (kein Override).** Kollidiert der neue Slot mit einem
   anderen Termin DESSELBEN Technikers, schlägt die Position mit Konfliktdetails
   fehl; der alte Slot bleibt. Das ist konsistent mit dem Batch-Flow und dem
   physischen DB-Netz: Migration 017 verbietet überlappende Techniker-Slots per
   Exclusion-Constraint — ein Override wäre nur scheinbar möglich und würde an der
   DB scheitern.
4. **Frontend — Inline-Editor je Zeile.** In „Aufgaben" bekommt jede terminierte
   Aufgabe (office) eine Aktion „Umterminieren", die eine kompakte Editor-Zeile
   (Datum, Uhrzeit, Dauer, Techniker) direkt unter der Zeile aufklappt, aus dem
   aktuellen Termin vorbelegt. Speichern ruft `reschedule`; ein Konflikt bleibt
   inline stehen (mit den kollidierenden Anlagen), der Editor bleibt offen.

## Begründung
- **Wiederverwendung statt Parallelpfad:** derselbe Scheduler garantiert identische
  Regeln (Selbst-Ausschluss, Status, Konflikt gegen Bestand) für Batch UND
  Einzel-Umtermin — keine divergente zweite Implementierung, die driften könnte.
- **office-gated:** Terminierung/Umterminierung ist Büro/Dispo (ADR-0014); ein
  Techniker-Token wird mit 403 abgewiesen (per `TaskRescheduleTests` belegt).
- **Kein Override:** das DB-Netz ist die letzte Instanz; die UI verspricht nichts,
  was die DB nicht hält.

## Konsequenzen / Grenzen
- Der Endpoint terminiert bewusst NUR bereits terminierbare Aufgaben (Status
  `scheduled` bzw. `due`/`postponed`); erledigte/stornierte werden abgewiesen —
  dieselbe Grenze wie im Batch.
- Offline: das Umterminieren ist online-only (keine Outbox) — anders als die
  Feldarbeit (Protokolle) ist Dispo eine Online-Bürotätigkeit; ein Offline-Queueing
  mit Konflikt-Nachlauf wäre über-engineered fürs MVP. Bewusst offen gelassen.
