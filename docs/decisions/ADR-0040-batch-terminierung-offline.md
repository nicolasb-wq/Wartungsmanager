# ADR-0040: Sammel-/Batch-Terminierung offline-fähig

Status: akzeptiert (2026-07-22).
Bezug: `lib/offlineTasks.ts` (`bulkSchedule`), `pages/Aufgaben.tsx` (Batch-Aktion).
Baut auf ADR-0033 (Umterminieren offline) + ADR-0037 (Einzel-Terminieren offline).

## Kontext
Die Einzel-Terminierung einer fälligen Aufgabe ist seit ADR-0037 offline-fähig; die
**Sammel-Terminierung** auf der Aufgaben-Seite (mehrere Aufgaben auswählen → einem
Techniker als lückenlose Anschlusstermine zuweisen) rief dagegen weiter direkt
`tasksApi.bulkSchedule` — im Funkloch scheiterte sie also. Gerade die Disposition
mehrerer Wartungen am Stück ist aber ein typischer Außendienst-Vorgang ohne stabiles
Netz (Keller, Heizungsraum).

## Entscheidung
`offlineTasks` bekommt eine `bulkSchedule(items)`-Methode analog zu `reschedule`:
- **online:** ein Aufruf an `base.bulkSchedule` (atomarer Konflikt-Report des Servers,
  unverändert),
- **offline (Netzfehler):** jede Position wandert einzeln in **dieselbe** `taskOutbox`
  wie das Umterminieren (ein Schlüssel je Aufgabe, `reschedule:<taskId>`), und die
  Methode gibt für alle Positionen ein optimistisches `success`-Ergebnis zurück.

Die Aufgaben-Seite ruft jetzt `offlineTasks.bulkSchedule` mit `networkMode: 'always'`.
Der bestehende optimistische Overlay (`overlayReschedules`) zeigt die Aufgaben sofort
als `scheduled`; der bestehende Auto-Sync (`startProtocolAutoSync`) spielt beim Reconnect
jede Position über `base.reschedule` nach.

## Begründung
- **Ein Slot-Format, ein Outbox-Mechanismus.** Eine `BulkScheduleItem`-Position
  (`taskId`, `technicianId`, `start`, `end`) ist identisch zu einer Reschedule-Position,
  und der Reschedule-Endpoint setzt `due/postponed → scheduled` genauso wie
  bulk-schedule. Die Batch-Terminierung braucht deshalb **keinen** neuen Endpoint, keine
  Migration und keine zweite Outbox — sie füllt die vorhandene Task-Outbox mit N
  Einträgen. Das hält die Sync-/Konflikt-Logik an genau EINER Stelle.
- **Slots werden bei der Auswahl gelegt.** Die lückenlosen Anschluss-Slots (ab Startzeit,
  Dauer je Wartung) berechnet die Seite schon beim Klick; die Outbox speichert fertige
  `start`/`end` je Position. Offline entsteht also dieselbe Terminfolge wie online.

## Konsequenzen / Grenzen
- **Konflikte offline erst beim Sync.** Online meldet bulk-schedule Konflikte atomar
  vorab. Offline spielt der Sync die Positionen **einzeln** nach; kollidieren zwei
  Positionen (Techniker-Überschneidung, DB-Netz aus Migration 017), meldet der bekannte
  Konflikt-Nachlauf (ADR-0033) den betroffenen Eintrag im Sync-Status — kein
  Sofort-Report. Bewusst belassen: im Funkloch ist ein optimistischer Plan mit
  Nachlauf-Korrektur besser als gar keine Disposition.
- **LWW je Aufgabe.** Wird dieselbe Aufgabe vor dem Sync mehrfach (per Batch und/oder
  einzeln) terminiert, überlebt nur der letzte Stand — derselbe Schlüssel.
- **Bewiesen:**
  - 2 neue Vitest (`offlineTasks.bulkSchedule`): offline → alle Positionen in die Outbox
    + optimistisch, Reconnect spielt jede nach; online → direkt an den Server, kein
    Outbox-Umweg. 138 Vitest gesamt, tsc + Build grün.
  - Browser-E2E `offline-batch-schedule-e2e`: drei fällige Aufgaben OFFLINE in einem
    Rutsch terminieren → „3 terminiert" + 3 durable Outbox-Einträge → Server noch fällig
    → Reconnect → alle drei `scheduled` mit lückenlosen Slots 08:00/09:00/10:00 → Outbox
    leer. In die gesammelte E2E-Suite aufgenommen.
