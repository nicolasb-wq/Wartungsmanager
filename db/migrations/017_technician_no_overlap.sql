-- 017_technician_no_overlap.sql
-- Code-Review-Befund (Race Condition): Die Batch-Terminierung (AP 5.2) prüft
-- Terminkonflikte NUR im Anwendungscode (lesen → rechnen → schreiben). Zwei
-- gleichzeitige Terminierungen desselben Technikers konnten so beide denselben
-- freien Slot lesen und BEIDE schreiben ⇒ physische Doppelbuchung (ein Techniker
-- kann nicht an zwei Orten sein). Zweites Netz auf DB-Ebene, analog zu
-- ux_task_plan_duefrom_open (004) und den Freeze-Triggern (008/009): eine
-- Ausschluss-Bedingung (EXCLUDE) verbietet überlappende Zeitfenster je Techniker
-- PHYSISCH — egal über wie viele Transaktionen der Schreibversuch kommt.
--
-- Halboffene Fenster [start, ende): tstzrange ist per Default '[)', identisch zur
-- App-Logik (ScheduleConflicts.Overlaps) — Anschlusstermine (9:00 Ende / 9:00
-- Beginn) sind KEIN Konflikt. btree_gist erlaubt die Gleichheit (=) auf
-- assigned_user_id im GiST-Index neben dem Range-Überlappungs-Operator (&&).

CREATE EXTENSION IF NOT EXISTS btree_gist;

-- Defensive Integritätsregel: Ende muss nach dem Beginn liegen (NULLs erlaubt =
-- noch nicht terminiert). Fängt kaputte Bereiche ab, bevor tstzrange sie sähe.
ALTER TABLE maintenance_task
    ADD CONSTRAINT ck_task_scheduled_order
    CHECK (scheduled_start IS NULL OR scheduled_end IS NULL OR scheduled_end > scheduled_start);

ALTER TABLE maintenance_task
    ADD CONSTRAINT ex_task_technician_no_overlap
    EXCLUDE USING gist (
        assigned_user_id WITH =,
        tstzrange(scheduled_start, scheduled_end) WITH &&
    )
    WHERE (assigned_user_id IS NOT NULL
           AND scheduled_start IS NOT NULL AND scheduled_end IS NOT NULL
           AND status <> 'cancelled');
