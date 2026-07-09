-- rls_isolation_test.sql — DER WICHTIGSTE TEST DES PROJEKTS (AP 1.2)
-- Läuft als wm_app (NICHT Owner, NICHT Superuser — sonst ist der Test wertlos!).
-- Beweist: Mit Tenant-Kontext A ist Kunde B unter keinen Umständen lesbar,
-- auch nicht per Raw-SQL. Bricht bei Verletzung hart ab (RAISE EXCEPTION).

\set ON_ERROR_STOP on

-- Sicherstellen, dass wir wirklich als wm_app laufen
DO $$
BEGIN
    IF current_user <> 'wm_app' THEN
        RAISE EXCEPTION 'Test muss als wm_app laufen, ist aber: %', current_user;
    END IF;
    IF (SELECT rolsuper FROM pg_roles WHERE rolname = current_user) THEN
        RAISE EXCEPTION 'wm_app darf kein Superuser sein!';
    END IF;
END $$;

-- ---- Setup: Kontext A → Org A + Kunde A anlegen -----------------------------
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
INSERT INTO organization (id, name) VALUES
    ('11111111-1111-1111-1111-111111111111', 'Org A – Heizungsbau Andersen');
INSERT INTO customer (id, organization_id, display_name, postal_code) VALUES
    ('aaaaaaaa-0000-0000-0000-000000000001',
     '11111111-1111-1111-1111-111111111111', 'Kunde A', '20095');
COMMIT;

-- ---- Setup: Kontext B → Org B + Kunde B anlegen -----------------------------
BEGIN;
SELECT set_config('app.current_org', '22222222-2222-2222-2222-222222222222', true);
INSERT INTO organization (id, name) VALUES
    ('22222222-2222-2222-2222-222222222222', 'Org B – Sanitär Berg');
INSERT INTO customer (id, organization_id, display_name, postal_code) VALUES
    ('bbbbbbbb-0000-0000-0000-000000000001',
     '22222222-2222-2222-2222-222222222222', 'Kunde B', '80331');
COMMIT;

-- ============================================================================
-- TEST 1: Kontext A sieht exakt 1 Kunden — und zwar Kunde A
-- ============================================================================
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
DECLARE n int; leak int;
BEGIN
    SELECT count(*) INTO n FROM customer;
    IF n <> 1 THEN RAISE EXCEPTION 'FAIL T1: erwartet 1 Kunde, gesehen %', n; END IF;

    -- Gezielter Zugriff auf Kunde B per ID (Raw-SQL-Angriff): muss 0 Zeilen liefern
    SELECT count(*) INTO leak FROM customer
        WHERE id = 'bbbbbbbb-0000-0000-0000-000000000001';
    IF leak <> 0 THEN RAISE EXCEPTION 'FAIL T1: DATENLECK! Kunde B lesbar aus Kontext A'; END IF;

    RAISE NOTICE 'PASS T1: Kontext A sieht nur eigene Kunden';
END $$;

-- ============================================================================
-- TEST 2: Kontext A kann Kunde B weder ändern noch löschen (0 rows affected)
-- ============================================================================
DO $$
DECLARE n int;
BEGIN
    UPDATE customer SET display_name = 'GEHACKT'
        WHERE id = 'bbbbbbbb-0000-0000-0000-000000000001';
    GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 0 THEN RAISE EXCEPTION 'FAIL T2: UPDATE auf fremden Kunden möglich!'; END IF;

    DELETE FROM customer WHERE id = 'bbbbbbbb-0000-0000-0000-000000000001';
    GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 0 THEN RAISE EXCEPTION 'FAIL T2: DELETE auf fremden Kunden möglich!'; END IF;

    RAISE NOTICE 'PASS T2: Fremde Daten sind schreibgeschützt';
END $$;

-- ============================================================================
-- TEST 3: INSERT mit fremder organization_id wird abgewiesen (WITH CHECK)
-- ============================================================================
DO $$
BEGIN
    BEGIN
        INSERT INTO customer (organization_id, display_name)
        VALUES ('22222222-2222-2222-2222-222222222222', 'Eingeschleust');
        RAISE EXCEPTION 'FAIL T3: INSERT unter fremder Org möglich!';
    EXCEPTION WHEN insufficient_privilege OR check_violation THEN
        RAISE NOTICE 'PASS T3: INSERT unter fremder Org abgewiesen (%)', SQLSTATE;
    END;
END $$;
COMMIT;

-- ============================================================================
-- TEST 4: Ohne gesetzten Tenant-Kontext → gar kein Zugriff (Fail-Closed)
-- ============================================================================
BEGIN;
DO $$
BEGIN
    BEGIN
        PERFORM count(*) FROM customer;
        -- current_setting ohne Wert wirft Fehler ⇒ Policy nicht auswertbar ⇒ Abbruch
        RAISE EXCEPTION 'FAIL T4: Zugriff ohne Tenant-Kontext möglich!';
    EXCEPTION WHEN undefined_object OR invalid_text_representation THEN
        RAISE NOTICE 'PASS T4: Ohne Tenant-Kontext fail-closed (%)', SQLSTATE;
    END;
END $$;
ROLLBACK;

-- ============================================================================
-- TEST 5: set_config(..., true) ist transaktionslokal (Pooling-Falle!)
-- Nach COMMIT der vorherigen Transaktion darf app.current_org nicht "kleben".
-- ============================================================================
DO $$
DECLARE v text;
BEGIN
    v := current_setting('app.current_org', true);  -- missing_ok=true → NULL/leer
    IF v IS NOT NULL AND v <> '' THEN
        RAISE EXCEPTION 'FAIL T5: Tenant-Kontext klebt an der Verbindung: %', v;
    END IF;
    RAISE NOTICE 'PASS T5: Tenant-Kontext ist transaktionslokal';
END $$;

-- ============================================================================
-- TEST 6: Katalog-Sonderpolicy — System-Einträge sichtbar, fremde Org-Einträge nicht
-- ============================================================================
BEGIN;
SELECT set_config('app.current_org', '22222222-2222-2222-2222-222222222222', true);
INSERT INTO asset_category (organization_id, name, default_interval_months)
VALUES ('22222222-2222-2222-2222-222222222222', 'Spezialkessel Org B', 12);
COMMIT;

BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
DECLARE sys int; fremd int;
BEGIN
    SELECT count(*) INTO sys FROM asset_category WHERE organization_id IS NULL;
    IF sys < 10 THEN RAISE EXCEPTION 'FAIL T6: System-Katalog nicht sichtbar (%)', sys; END IF;

    SELECT count(*) INTO fremd FROM asset_category WHERE name = 'Spezialkessel Org B';
    IF fremd <> 0 THEN RAISE EXCEPTION 'FAIL T6: Fremder Katalogeintrag sichtbar!'; END IF;

    RAISE NOTICE 'PASS T6: Katalog-Policy korrekt (System sichtbar, fremd unsichtbar)';
END $$;
COMMIT;

-- ============================================================================
-- TEST 7 (Review-Befund 4): Audit-Eintrag unter fremder Org wird abgewiesen
-- ============================================================================
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
BEGIN
    -- eigener Eintrag: erlaubt
    INSERT INTO audit_log (organization_id, entity, entity_id, action)
    VALUES ('11111111-1111-1111-1111-111111111111', 'customer', 'x', 'update');
    -- fremder Eintrag: MUSS scheitern
    BEGIN
        INSERT INTO audit_log (organization_id, entity, entity_id, action)
        VALUES ('22222222-2222-2222-2222-222222222222', 'customer', 'x', 'update');
        RAISE EXCEPTION 'FAIL T7: Audit-Eintrag unter fremder Org möglich!';
    EXCEPTION WHEN insufficient_privilege OR check_violation THEN
        RAISE NOTICE 'PASS T7: Audit-Log gegen Org-Spoofing gehärtet (%)', SQLSTATE;
    END;
END $$;
COMMIT;

\echo '=== RLS-ISOLATIONSTEST: ALLE TESTS BESTANDEN ==='

