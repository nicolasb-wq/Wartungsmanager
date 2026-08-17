-- person_mapping_test.sql — CC-1: Konto→Person-Mapping (Migration 067)
-- Läuft als wm_app (NICHT Owner, NICHT Superuser — sonst ist der Test wertlos).
--
-- Bewiesen werden die Zusicherungen, die NICHT im Anwendungscode stehen dürfen,
-- weil sie bei zwei gleichzeitigen Anfragen sonst durchrutschen:
--   M1  höchstens EIN aktives Mapping je Konto (R3/DEC-610, WM-IDMAP §23 Fall 7)
--   M2  eine Person darf MEHRERE Konten haben (DEC-540/590, §15)
--   M3  Vorschläge dürfen nebeneinander bestehen (der strittige Fall)
--   M4  Ebene 2 und die damalige Auflösung sind unveränderlich (DEC-590)
--   M5  ein abgeschlossener Stand bleibt abgeschlossen
--   M6  Korrektur ist möglich, ohne den alten Stand anzufassen
--   M7  Mandantentrennung: fremdes Mapping ist nicht lesbar und nicht änderbar
--   M8  kein DELETE für die Anwendung (append-only)
--   M9  ungemappt ist ein GÜLTIGER Zustand — nichts erzwingt ein Mapping

\set ON_ERROR_STOP on

DO $$
BEGIN
    IF current_user <> 'wm_app' THEN
        RAISE EXCEPTION 'Test muss als wm_app laufen, ist aber: %', current_user;
    END IF;
    IF (SELECT rolsuper FROM pg_roles WHERE rolname = current_user) THEN
        RAISE EXCEPTION 'wm_app darf kein Superuser sein!';
    END IF;
END $$;

-- ---- Setup: zwei Organisationen mit je einem Konto --------------------------
BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000a', true);
INSERT INTO organization (id, name) VALUES
    ('cc100000-0000-0000-0000-00000000000a', 'CC1 Org A');
INSERT INTO app_user (id, organization_id, email, display_name, role) VALUES
    ('cc1a0000-0000-0000-0000-000000000001',
     'cc100000-0000-0000-0000-00000000000a', 'a1@cc1.test', 'Konto A1', 'technician'),
    ('cc1a0000-0000-0000-0000-000000000002',
     'cc100000-0000-0000-0000-00000000000a', 'a2@cc1.test', 'Konto A2', 'technician');
COMMIT;

BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000b', true);
INSERT INTO organization (id, name) VALUES
    ('cc100000-0000-0000-0000-00000000000b', 'CC1 Org B');
INSERT INTO app_user (id, organization_id, email, display_name, role) VALUES
    ('cc1b0000-0000-0000-0000-000000000001',
     'cc100000-0000-0000-0000-00000000000b', 'b1@cc1.test', 'Konto B1', 'technician');
INSERT INTO person_mapping
    (id, organization_id, app_user_id, canonical_person_ref, status, evidence_kind)
VALUES
    ('cc1b0000-0000-0000-0000-0000000000f1',
     'cc100000-0000-0000-0000-00000000000b', 'cc1b0000-0000-0000-0000-000000000001',
     'person:B-1', 'active', 'admin_validation');
COMMIT;

-- ---- M9: ungemappt ist ein gültiger Zustand --------------------------------
BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000a', true);
DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM person_mapping
     WHERE app_user_id = 'cc1a0000-0000-0000-0000-000000000001';
    IF n <> 0 THEN
        RAISE EXCEPTION 'FAIL M9: Konto A1 sollte ungemappt sein, hat aber % Mapping(s)', n;
    END IF;
    RAISE NOTICE 'PASS M9: ungemappt ist ein gueltiger Zustand (nichts erzwingt ein Mapping)';
END $$;
COMMIT;

-- ---- M1/M3: höchstens EIN aktives Mapping je Konto -------------------------
BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000a', true);
INSERT INTO person_mapping
    (id, organization_id, app_user_id, canonical_person_ref, status, evidence_kind, validated_at)
VALUES
    ('cc1a0000-0000-0000-0000-0000000000f1',
     'cc100000-0000-0000-0000-00000000000a', 'cc1a0000-0000-0000-0000-000000000001',
     'person:A-1', 'active', 'manual_confirmation', now());
DO $$
BEGIN
    -- Zweite AKTIVE Zuordnung desselben Kontos auf eine ANDERE Person: das ist
    -- „zwei Personen beanspruchen dasselbe Konto" und ausdruecklich unzulaessig.
    BEGIN
        INSERT INTO person_mapping
            (organization_id, app_user_id, canonical_person_ref, status, evidence_kind)
        VALUES ('cc100000-0000-0000-0000-00000000000a',
                'cc1a0000-0000-0000-0000-000000000001', 'person:FREMD', 'active', 'admin_validation');
        RAISE EXCEPTION 'FAIL M1: zweites AKTIVES Mapping je Konto wurde NICHT verhindert!';
    EXCEPTION WHEN unique_violation THEN
        RAISE NOTICE 'PASS M1: hoechstens ein aktives Mapping je Konto (physisch erzwungen)';
    END;
    -- Ein VORSCHLAG daneben ist dagegen erlaubt — das ist der zu klaerende Fall.
    INSERT INTO person_mapping
        (organization_id, app_user_id, canonical_person_ref, status, evidence_kind)
    VALUES ('cc100000-0000-0000-0000-00000000000a',
            'cc1a0000-0000-0000-0000-000000000001', 'person:VORSCHLAG', 'proposed', 'import_source');
    RAISE NOTICE 'PASS M3: Vorschlaege duerfen neben dem aktiven Stand bestehen';
END $$;
COMMIT;

-- ---- M2: eine Person darf MEHRERE Konten haben -----------------------------
BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000a', true);
DO $$
BEGIN
    INSERT INTO person_mapping
        (organization_id, app_user_id, canonical_person_ref, status, evidence_kind, validated_at)
    VALUES ('cc100000-0000-0000-0000-00000000000a',
            'cc1a0000-0000-0000-0000-000000000002', 'person:A-1', 'active', 'admin_validation', now());
    RAISE NOTICE 'PASS M2: dieselbe Person darf mehrere Konten referenzieren (0..n)';
END $$;
COMMIT;

-- ---- M4: Ebene 2 und die damalige Auflösung sind unveränderlich ------------
BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000a', true);
DO $$
BEGIN
    BEGIN
        UPDATE person_mapping SET canonical_person_ref = 'person:UMGESCHRIEBEN'
         WHERE id = 'cc1a0000-0000-0000-0000-0000000000f1';
        RAISE EXCEPTION 'FAIL M4a: Personauflösung eines bestehenden Stands war aenderbar!';
    EXCEPTION WHEN raise_exception THEN
        IF position('FAIL M4a' in SQLERRM) > 0 THEN RAISE; END IF;
        RAISE NOTICE 'PASS M4a: damalige Personauflösung ist unveraenderlich';
    END;
    BEGIN
        UPDATE person_mapping SET app_user_id = 'cc1a0000-0000-0000-0000-000000000002'
         WHERE id = 'cc1a0000-0000-0000-0000-0000000000f1';
        RAISE EXCEPTION 'FAIL M4b: lokale Herkunft (Ebene 2) war aenderbar!';
    EXCEPTION WHEN raise_exception THEN
        IF position('FAIL M4b' in SQLERRM) > 0 THEN RAISE; END IF;
        RAISE NOTICE 'PASS M4b: lokale Herkunft (Ebene 2) ist unveraenderlich';
    END;
END $$;
COMMIT;

-- ---- M6: Korrektur schliesst ab und legt NEU an; M5: kein Wiederoeffnen ----
BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000a', true);
-- Korrektur Schritt 1: alten Stand ABSCHLIESSEN (erlaubt: valid_to + Endstatus).
UPDATE person_mapping
   SET status = 'superseded', valid_to = now()
 WHERE id = 'cc1a0000-0000-0000-0000-0000000000f1';
-- Korrektur Schritt 2: NEUER Stand mit Ablösebezug.
INSERT INTO person_mapping
    (id, organization_id, app_user_id, canonical_person_ref, status, evidence_kind,
     validated_at, supersedes_id, note)
VALUES
    ('cc1a0000-0000-0000-0000-0000000000f2',
     'cc100000-0000-0000-0000-00000000000a', 'cc1a0000-0000-0000-0000-000000000001',
     'person:A-KORRIGIERT', 'active', 'admin_validation', now(),
     'cc1a0000-0000-0000-0000-0000000000f1', 'Korrektur nach Klaerung');
DO $$
DECLARE alt_ref text; alt_bis timestamptz;
BEGIN
    SELECT canonical_person_ref, valid_to INTO alt_ref, alt_bis
      FROM person_mapping WHERE id = 'cc1a0000-0000-0000-0000-0000000000f1';
    IF alt_ref <> 'person:A-1' OR alt_bis IS NULL THEN
        RAISE EXCEPTION 'FAIL M6: alter Stand wurde veraendert (ref=%, bis=%)', alt_ref, alt_bis;
    END IF;
    RAISE NOTICE 'PASS M6: Korrektur legt neuen Stand an, alter bleibt unveraendert erhalten';
    BEGIN
        UPDATE person_mapping SET valid_to = NULL
         WHERE id = 'cc1a0000-0000-0000-0000-0000000000f1';
        RAISE EXCEPTION 'FAIL M5: abgeschlossener Stand liess sich wieder oeffnen!';
    EXCEPTION WHEN raise_exception THEN
        IF position('FAIL M5' in SQLERRM) > 0 THEN RAISE; END IF;
        RAISE NOTICE 'PASS M5: abgeschlossener Stand bleibt abgeschlossen';
    END;
END $$;
COMMIT;

-- ---- M7: Mandantentrennung -------------------------------------------------
BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000a', true);
DO $$
DECLARE n int;
BEGIN
    -- Org A darf das Mapping von Org B NICHT sehen …
    SELECT count(*) INTO n FROM person_mapping
     WHERE id = 'cc1b0000-0000-0000-0000-0000000000f1';
    IF n <> 0 THEN
        RAISE EXCEPTION 'FAIL M7a: fremdes Mapping ist lesbar (% Zeilen)!', n;
    END IF;
    RAISE NOTICE 'PASS M7a: fremdes Mapping ist nicht lesbar (RLS)';
    -- … und auch nicht per Personreferenz aufloesen (kein Korrelationskanal).
    SELECT count(*) INTO n FROM person_mapping WHERE canonical_person_ref = 'person:B-1';
    IF n <> 0 THEN
        RAISE EXCEPTION 'FAIL M7b: fremde Personreferenz war org-uebergreifend aufloesbar!';
    END IF;
    RAISE NOTICE 'PASS M7b: keine organisationsuebergreifende Personauflösung';
    -- … und nicht aendern (UPDATE trifft 0 Zeilen).
    UPDATE person_mapping SET status = 'ended'
     WHERE id = 'cc1b0000-0000-0000-0000-0000000000f1';
    IF FOUND THEN
        RAISE EXCEPTION 'FAIL M7c: fremdes Mapping war aenderbar!';
    END IF;
    RAISE NOTICE 'PASS M7c: fremdes Mapping ist nicht aenderbar';
END $$;
COMMIT;

-- ---- M8: kein DELETE für die Anwendung -------------------------------------
BEGIN;
SELECT set_config('app.current_org', 'cc100000-0000-0000-0000-00000000000a', true);
DO $$
BEGIN
    BEGIN
        DELETE FROM person_mapping WHERE id = 'cc1a0000-0000-0000-0000-0000000000f2';
        RAISE EXCEPTION 'FAIL M8: die Anwendung konnte einen Mappingstand loeschen!';
    EXCEPTION WHEN insufficient_privilege THEN
        RAISE NOTICE 'PASS M8: kein DELETE-Privileg fuer wm_app (append-only)';
    END;
END $$;
ROLLBACK;

\echo '=== PERSON-MAPPING-TEST (CC-1): ALLE TESTS BESTANDEN ==='
