# ADR-0011: Techniker-Überlappungssperre nur für AKTIVE Buchungen

Status: akzeptiert (2026-07-18, Cross-Audit) · Bezug: Migration 017 → 020

## Kontext
Migration 017 verbietet Doppelbuchungen eines Technikers physisch über einen
GiST-Ausschluss-Constraint (`ex_task_technician_no_overlap`, `btree_gist` +
`tstzrange`). Die ursprüngliche Bedingung lautete `... AND status <> 'cancelled'`
— der Constraint belegte den Zeit-Slot also für JEDE nicht stornierte Aufgabe mit
gesetztem `scheduled_start/end`, inklusive `completed`, `failed` und `postponed`.

Die Anwendungslogik der Konfliktprüfung (`BulkScheduler` /
`GetSlotsForTechniciansAsync`) betrachtet aber nur **aktive** Buchungen als
belegt: `BookedStatuses = { Scheduled, Confirmed, InProgress }`. Dadurch entstand
ein **Drift zwischen DB-Netz und App-Semantik**: Eine Bulk-Terminierung, die
zeitlich mit einem längst **abgeschlossenen** Einsatz überlappte, sah die App als
konfliktfrei; die DB wies sie aber als `exclusion_violation` ab. Der Adapter
meldete das als „rejected" zurück → der Nutzer sah eine **unerklärliche
Ablehnung**, für die die UI keinen Grund anzeigen konnte (der App-seitige
Konfliktbericht war leer). Aufgedeckt vom Backend-Sicherheits-Audit.

## Entscheidung
**Der Constraint gilt fortan nur für aktive Buchungen — die WHERE-Bedingung wird
an `BookedStatuses` angeglichen:**

```sql
-- Migration 020
WHERE (assigned_user_id IS NOT NULL
       AND scheduled_start IS NOT NULL AND scheduled_end IS NOT NULL
       AND status IN ('scheduled', 'confirmed', 'in_progress'));
```

Nicht die App wird an die DB angepasst, sondern die DB an die (fachlich richtige)
App-Semantik: Ein **historischer** (abgeschlossener/fehlgeschlagener) Slot ist
kein realer Konflikt mehr und blockiert die Neuplanung nicht.

## Begründung
- **Ein abgeschlossener Einsatz ist Vergangenheit**, kein belegter Termin. Ihn als
  Doppelbuchungs-Konflikt zu behandeln ist fachlich falsch — der eigentliche
  Zweck (zwei **aktive** Zusagen dürfen sich nicht überlappen) bleibt vollständig
  erhalten.
- **DB-Netz und App-Prüfung treffen jetzt dieselbe Aussage** → keine „stillen"
  Ablehnungen mehr, die die App nicht erklären kann. Single source of truth für
  „belegt" ist `BookedStatuses`, an genau einer Stelle definiert.
- Die halboffene Slot-Konvention `[start, ende)` (Anschlusstermine erlaubt) und
  das `btree_gist`-Verfahren bleiben unverändert.

## Konsequenzen
- **`BookedStatuses` (Infrastruktur) und die Constraint-WHERE (DB) MÜSSEN synchron
  bleiben.** Ändert sich die Menge der „belegenden" Stati, sind BEIDE Stellen
  anzupassen — als Kopplung im Constraint-Kommentar und hier festgehalten.
- Der Ausschluss-Constraint schützt weiterhin gegen parallele Schreibvorgänge
  (TOCTOU): Selbst wenn zwei Transaktionen gleichzeitig aktiv buchen, greift das
  DB-Netz. Der App-seitige Vorabcheck ist nur Komfort/Fehlermeldung, nicht die
  Sicherheitsinstanz.
- Bewiesen durch SQL-Test S6 (`schedule_overlap_test.sql`): ein abgeschlossener
  Einsatz blockiert die Neuplanung im selben Slot nicht mehr; S1–S4 (aktive
  Overlaps) bleiben blockiert.
