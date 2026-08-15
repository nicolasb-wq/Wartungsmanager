-- Beweist die Freeze-Garantie (läuft als wm_app)
\set ON_ERROR_STOP on
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);

-- Protokoll mit client-generierter UUID + zwei Prüfpunkte anlegen (Task aus Dedup-Test)
INSERT INTO protocol (id, organization_id, task_id) VALUES
 ('aaaaaaaa-0000-0000-0000-0000000000d1','11111111-1111-1111-1111-111111111111',
  'aaaaaaaa-0000-0000-0000-0000000000c1');
INSERT INTO protocol_item (organization_id, protocol_id, position, label, item_type, result, measured_value, unit) VALUES
 ('11111111-1111-1111-1111-111111111111','aaaaaaaa-0000-0000-0000-0000000000d1',10,'Sichtprüfung','check','ok',NULL,NULL),
 ('11111111-1111-1111-1111-111111111111','aaaaaaaa-0000-0000-0000-0000000000d1',20,'Anlagendruck','measurement','ok',1.8,'bar');

-- P1: Entwurf ist änderbar (Autosave-Pfad)
UPDATE protocol_item SET measured_value = 1.9
 WHERE protocol_id='aaaaaaaa-0000-0000-0000-0000000000d1' AND position=20;
DO $$ BEGIN RAISE NOTICE 'PASS P1: Entwurf bleibt per Autosave änderbar'; END $$;

-- Abschluss (macht später der complete-Endpoint: Hash rein, Status um)
UPDATE protocol SET status='completed', completed_at=now(),
    content_hash='0000000000000000000000000000000000000000000000000000000000000000',
    signer_name='M. Mustermann'
 WHERE id='aaaaaaaa-0000-0000-0000-0000000000d1';
COMMIT;

-- P2–P5: JEDE Änderung nach Abschluss muss physisch scheitern
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
BEGIN
    BEGIN
        UPDATE protocol_item SET measured_value = 99
         WHERE protocol_id='aaaaaaaa-0000-0000-0000-0000000000d1' AND position=20;
        RAISE EXCEPTION 'FAIL P2: Messwert nach Abschluss änderbar!';
    EXCEPTION WHEN raise_exception THEN
        RAISE NOTICE 'PASS P2: Prüfpunkt-UPDATE nach Abschluss blockiert';
    END;
    BEGIN
        INSERT INTO protocol_item (organization_id, protocol_id, position, label)
        VALUES ('11111111-1111-1111-1111-111111111111',
                'aaaaaaaa-0000-0000-0000-0000000000d1', 30, 'Nachträglich');
        RAISE EXCEPTION 'FAIL P3: Prüfpunkt nach Abschluss einfügbar!';
    EXCEPTION WHEN raise_exception THEN
        RAISE NOTICE 'PASS P3: Prüfpunkt-INSERT nach Abschluss blockiert';
    END;
    BEGIN
        DELETE FROM protocol_item WHERE protocol_id='aaaaaaaa-0000-0000-0000-0000000000d1';
        RAISE EXCEPTION 'FAIL P4: Prüfpunkte nach Abschluss löschbar!';
    EXCEPTION WHEN raise_exception THEN
        RAISE NOTICE 'PASS P4: Prüfpunkt-DELETE nach Abschluss blockiert';
    END;
    BEGIN
        UPDATE protocol SET signer_name='Gefälscht'
         WHERE id='aaaaaaaa-0000-0000-0000-0000000000d1';
        RAISE EXCEPTION 'FAIL P5: Protokoll-Kopf nach Abschluss änderbar!';
    EXCEPTION WHEN raise_exception THEN
        RAISE NOTICE 'PASS P5: Protokoll-Kopf nach Abschluss blockiert (inkl. Wieder-Öffnen)';
    END;
END $$;
ROLLBACK;

-- P6 (Migration 064): Zu EINER Wartungsaufgabe gehört GENAU EIN Protokoll.
-- Ohne diese Regel legte eine Startwiederholung mit frischer Client-UUID (Offline-Outbox)
-- ein zweites eingefrorenes „revisionssicheres" Dokument zur selben Wartung an — samt
-- zweitem Mängel-Satz und erneut überschriebenem plan.last_completed_on (Zyklus-Sprung).
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
BEGIN
    BEGIN
        INSERT INTO protocol (id, organization_id, task_id) VALUES
         ('aaaaaaaa-0000-0000-0000-0000000000d9','11111111-1111-1111-1111-111111111111',
          'aaaaaaaa-0000-0000-0000-0000000000c1');
        RAISE EXCEPTION 'FAIL P6: zweites Protokoll zur selben Aufgabe wurde NICHT verhindert!';
    EXCEPTION WHEN unique_violation THEN
        RAISE NOTICE 'PASS P6: je Aufgabe genau ein Protokoll (physisch erzwungen)';
    END;
END $$;
ROLLBACK;

-- P7 (Migration 065): Der Revisionsnachweis trägt seine REGELFASSUNG.
-- Ohne sie wäre nach jeder Regeländerung nicht mehr bestimmbar, nach welchen Regeln ein
-- gespeicherter content_hash entstand — jedes Altprotokoll erschiene beim Nachrechnen als
-- manipuliert. Altbestand steht deshalb auf 1; und die Fassung ist genauso eingefroren
-- wie der Hash selbst.
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
DECLARE v integer;
BEGIN
    SELECT content_hash_version INTO v FROM protocol
     WHERE id='aaaaaaaa-0000-0000-0000-0000000000d1';
    IF v IS DISTINCT FROM 1 THEN
        RAISE EXCEPTION 'FAIL P7: Altbestand muss Regelfassung 1 tragen, war %', v;
    END IF;
    RAISE NOTICE 'PASS P7: Altbestand trägt Regelfassung 1';
    BEGIN
        UPDATE protocol SET content_hash_version = 2
         WHERE id='aaaaaaaa-0000-0000-0000-0000000000d1';
        RAISE EXCEPTION 'FAIL P7b: Regelfassung nach Abschluss änderbar!';
    EXCEPTION WHEN raise_exception THEN
        RAISE NOTICE 'PASS P7b: Regelfassung nach Abschluss eingefroren';
    END;
END $$;
ROLLBACK;

\echo '=== PROTOKOLL-FREEZE-TEST: ALLE TESTS BESTANDEN ==='
