# ADR-0044: Bulk-Zuweisen („Nur zuweisen") offline-fähig

Status: akzeptiert (2026-07-22).
Bezug: `lib/offlineTasks.ts` (`bulkAssign`, generalisierte Task-Outbox),
`pages/Aufgaben.tsx`. Baut auf ADR-0033/0037/0040 (Task-Outbox) auf.

## Kontext
Die Aufgaben-Batch-Leiste bietet zwei Sammel-Aktionen: „Terminieren" (Slot + Techniker)
und „Nur zuweisen" (nur Techniker, grobe Disposition). „Terminieren" ist seit ADR-0040
offline-fähig — „Nur zuweisen" (`bulkAssign`) rief dagegen weiter direkt `tasksApi` und
scheiterte im Funkloch. Damit war die Batch-Leiste inkonsistent: eine Aktion offline, die
andere online-only.

## Entscheidung
Die Task-Outbox wird von „nur Umterminierungen" auf **zwei kinds** generalisiert:
`'reschedule'` (Slot + Techniker + Status→scheduled) und `'assign'` (Techniker ohne Slot).
**Ein Schlüssel je Aufgabe** über beide kinds ⇒ LWW: die letzte Aktion vor dem Sync
gewinnt (wer erst zuweist und dann terminiert, sendet nur die Terminierung — und
umgekehrt). `offlineTasks.bulkAssign` reicht online direkt an den Server durch; offline
schreibt es je Aufgabe einen `'assign'`-Eintrag, gibt optimistische Erfolge zurück und der
Auto-Sync spielt jede Zuweisung über `base.bulkAssign` nach.

Das optimistische Overlay **spiegelt die Server-Semantik exakt**: `bulkAssign` hebt eine
`due`/`postponed`-Aufgabe nach `scheduled` (Techniker gesetzt, **ohne** Slot), eine bereits
`scheduled`-Aufgabe bleibt scheduled (nur Techniker-Update). Das Overlay tut dasselbe, damit
die Offline-Sicht nicht beim Reconnect „umspringt".

## Begründung
- **Ein Mechanismus, zwei Aktionen.** Assign und Reschedule teilen sich Outbox, Flush-Kette,
  Konflikt-Nachlauf, `pendingIds` und den globalen Sync-Indikator (ADR-0039). Kein zweiter
  Store, keine parallele Sync-Logik — die kind-Diskriminante genügt.
- **LWW je Aufgabe, kind-übergreifend.** Ein Schlüssel pro Aufgabe verhindert
  widersprüchliche Doppel-Einträge (assign + reschedule gleichzeitig); die letzte
  Nutzeraktion ist die maßgebliche.
- **Overlay = Server.** Das Overlay reproduziert die due→scheduled-Anhebung, sonst zeigte
  die Offline-Sicht „fällig + Techniker" und der Sync flippte auf „terminiert" — verwirrend.

## Konsequenzen / Grenzen
- **Ablehnung erst beim Sync.** Ist eine Aufgabe zwischenzeitlich in einen nicht
  zuweisbaren Status gewandert, lehnt der Server beim Sync ab; der Eintrag verlässt die
  Outbox und die Ablehnung wird im Sync-Status gemeldet (wie beim Reschedule-Konflikt).
- **„Scheduled ohne Slot".** Die Zuweisung erzeugt einen terminierten Zustand ohne Termin
  — das ist die bestehende Server-Semantik (grobe Disposition), nicht neu.
- **Bewiesen:**
  - 4 neue Vitest (Overlay assign due→scheduled; bulkAssign offline→Outbox+Reconnect;
    LWW über kinds — erst zuweisen, dann terminieren ⇒ nur Terminierung reist; bulkAssign
    online direkt), 143 Vitest gesamt, tsc + Build grün.
  - Browser-E2E `offline-assign-e2e`: zwei fällige Aufgaben OFFLINE zuweisen → „2
    zugewiesen" + 2 durable Outbox-Einträge → Server noch unzugewiesen → Reconnect → beide
    `scheduled` mit Techniker, ohne Slot → Outbox leer. In die gesammelte Suite aufgenommen.
