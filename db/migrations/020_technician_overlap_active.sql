-- 020_technician_overlap_active.sql
-- Cross-Audit-Fix: Die Techniker-Überlappungssperre (017) galt für ALLE nicht
-- Entscheidung dokumentiert in docs/decisions/ADR-0011-techniker-overlap-aktive-buchungen.md
-- stornierten Aufgaben mit Slot (`status <> 'cancelled'`) — also auch für
-- abgeschlossene/fehlgeschlagene Einsätze. Die App-Konfliktprüfung
-- (BulkScheduler / GetSlotsForTechniciansAsync, BookedStatuses) betrachtet aber
-- nur AKTIVE Buchungen als belegt: scheduled / confirmed / in_progress. Dieser
-- Drift führte zu unerklärlichen „rejected"-Meldungen bei der Bulk-Terminierung
-- (die DB wies eine Überlappung mit einem längst erledigten Einsatz ab, die die
-- App nie gesehen hatte). Hier gleichen wir das DB-Netz an die App-Semantik an —
-- eine Doppelbuchung AKTIVER Termine bleibt physisch unmöglich; ein historischer
-- (abgeschlossener) Slot blockiert die Neuplanung nicht mehr.
ALTER TABLE maintenance_task DROP CONSTRAINT IF EXISTS ex_task_technician_no_overlap;

ALTER TABLE maintenance_task
    ADD CONSTRAINT ex_task_technician_no_overlap
    EXCLUDE USING gist (
        assigned_user_id WITH =,
        tstzrange(scheduled_start, scheduled_end) WITH &&
    )
    WHERE (assigned_user_id IS NOT NULL
           AND scheduled_start IS NOT NULL AND scheduled_end IS NOT NULL
           AND status IN ('scheduled', 'confirmed', 'in_progress'));
