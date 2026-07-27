-- Beweist das DB-Konfliktnetz gegen Techniker-Doppelbuchung (Migration 017),
-- läuft als wm_app. Alles in EINER Transaktion mit ROLLBACK — keine Spuren für
-- Folgetests. Nutzt die Anlage a1 aus dem Dedup-Test (wie der Freeze-Test dessen
-- Task nutzt) und legt einen eigenen Plan + eigene Aufgaben an.
\set ON_ERROR_STOP on
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);

INSERT INTO app_user (id, organization_id, email, display_name, role) VALUES
 ('bbbbbbbb-0000-0000-0000-0000000000e1','11111111-1111-1111-1111-111111111111',
  'overlap-t1@test.de','Techniker Eins','technician'),
 ('bbbbbbbb-0000-0000-0000-0000000000e2','11111111-1111-1111-1111-111111111111',
  'overlap-t2@test.de','Techniker Zwei','technician');

-- Eigene Anlage unter dem (committeten) Objekt aus dem Dedup-Test. Früher nutzte dieser Test
-- direkt Anlage a1 und legte einen ZWEITEN Plan darauf an — seit ux_plan_asset (v2-Fund V2-9:
-- höchstens ein Plan je Anlage) ist das verboten. a1 trägt bereits den committeten Plan b1.
INSERT INTO asset (id, organization_id, property_id, label) VALUES
 ('bbbbbbbb-0000-0000-0000-0000000000a9','11111111-1111-1111-1111-111111111111',
  'aaaaaaaa-0000-0000-0000-00000000000f','Overlap-Anlage');
INSERT INTO maintenance_plan (id, organization_id, asset_id, interval_months) VALUES
 ('bbbbbbbb-0000-0000-0000-0000000000b9','11111111-1111-1111-1111-111111111111',
  'bbbbbbbb-0000-0000-0000-0000000000a9', 12);

-- Drei Aufgaben — verschiedene due_from wegen ux_task_plan_duefrom_open (004).
INSERT INTO maintenance_task (id, organization_id, plan_id, due_from, due_until, status) VALUES
 ('bbbbbbbb-0000-0000-0000-0000000000f1','11111111-1111-1111-1111-111111111111',
  'bbbbbbbb-0000-0000-0000-0000000000b9','2027-01-01','2027-01-31','due'),
 ('bbbbbbbb-0000-0000-0000-0000000000f2','11111111-1111-1111-1111-111111111111',
  'bbbbbbbb-0000-0000-0000-0000000000b9','2027-02-01','2027-02-28','due'),
 ('bbbbbbbb-0000-0000-0000-0000000000f3','11111111-1111-1111-1111-111111111111',
  'bbbbbbbb-0000-0000-0000-0000000000b9','2027-03-01','2027-03-31','due');

-- S1: erste Terminierung (Techniker 1, 10:00–11:00) ist ok
UPDATE maintenance_task SET status='scheduled', assigned_user_id='bbbbbbbb-0000-0000-0000-0000000000e1',
  scheduled_start='2027-01-10 10:00+00', scheduled_end='2027-01-10 11:00+00'
 WHERE id='bbbbbbbb-0000-0000-0000-0000000000f1';
DO $$ BEGIN RAISE NOTICE 'PASS S1: Erste Terminierung angenommen'; END $$;

DO $$
BEGIN
    -- S2: Überlappung DESSELBEN Technikers (10:30–11:30) muss physisch scheitern
    BEGIN
        UPDATE maintenance_task SET status='scheduled', assigned_user_id='bbbbbbbb-0000-0000-0000-0000000000e1',
          scheduled_start='2027-01-10 10:30+00', scheduled_end='2027-01-10 11:30+00'
         WHERE id='bbbbbbbb-0000-0000-0000-0000000000f2';
        RAISE EXCEPTION 'FAIL S2: Techniker-Überlappung wurde zugelassen!';
    EXCEPTION WHEN exclusion_violation THEN
        RAISE NOTICE 'PASS S2: Techniker-Überlappung blockiert (exclusion_violation)';
    END;

    -- S3: Anschlusstermin (11:00–12:00) ist KEIN Konflikt (halboffen [start, ende))
    UPDATE maintenance_task SET status='scheduled', assigned_user_id='bbbbbbbb-0000-0000-0000-0000000000e1',
      scheduled_start='2027-01-10 11:00+00', scheduled_end='2027-01-10 12:00+00'
     WHERE id='bbbbbbbb-0000-0000-0000-0000000000f2';
    RAISE NOTICE 'PASS S3: Anschlusstermin (kein Overlap) angenommen';

    -- S4: gleicher Slot wie S1, aber ANDERER Techniker → ok
    UPDATE maintenance_task SET status='scheduled', assigned_user_id='bbbbbbbb-0000-0000-0000-0000000000e2',
      scheduled_start='2027-01-10 10:00+00', scheduled_end='2027-01-10 11:00+00'
     WHERE id='bbbbbbbb-0000-0000-0000-0000000000f3';
    RAISE NOTICE 'PASS S4: Gleicher Slot, anderer Techniker angenommen';

    -- S5: Stornierte Aufgaben zählen nicht (WHERE status <> cancelled). f1 (10:00–
    -- 11:00) stornieren, dann f2 GENAU in dieses Fenster legen (10:30–11:00,
    -- Techniker 1) — nur zulässig, WEIL f1 storniert ist.
    UPDATE maintenance_task SET status='cancelled' WHERE id='bbbbbbbb-0000-0000-0000-0000000000f1';
    UPDATE maintenance_task SET status='scheduled', assigned_user_id='bbbbbbbb-0000-0000-0000-0000000000e1',
      scheduled_start='2027-01-10 10:30+00', scheduled_end='2027-01-10 11:00+00'
     WHERE id='bbbbbbbb-0000-0000-0000-0000000000f2';
    RAISE NOTICE 'PASS S5: Storniert blockiert nicht (Overlap mit cancelled erlaubt)';

    -- S6 (Migration 020): ABGESCHLOSSENE Einsätze blockieren die Neuplanung nicht
    -- mehr — der Constraint gilt jetzt nur für scheduled/confirmed/in_progress
    -- (Angleichung an die App-Konfliktprüfung/BookedStatuses). f2 (e1, 10:30–11:00)
    -- abschließen, dann f1 in GENAU dieses Fenster (e1) legen — vor 020 hätte der
    -- abgeschlossene f2 das als exclusion_violation blockiert.
    UPDATE maintenance_task SET status='completed' WHERE id='bbbbbbbb-0000-0000-0000-0000000000f2';
    UPDATE maintenance_task SET status='scheduled', assigned_user_id='bbbbbbbb-0000-0000-0000-0000000000e1',
      scheduled_start='2027-01-10 10:30+00', scheduled_end='2027-01-10 11:00+00'
     WHERE id='bbbbbbbb-0000-0000-0000-0000000000f1';
    RAISE NOTICE 'PASS S6: Abgeschlossener Einsatz blockiert Neuplanung nicht (Migration 020)';
END $$;

ROLLBACK;
\echo '=== SCHEDULE-OVERLAP-TEST: ALLE TESTS BESTANDEN ==='
