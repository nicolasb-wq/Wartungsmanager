-- Beweist die Append-only-Garantie des Aktivitätsprotokolls (Migration 018),
-- läuft als wm_app. wm_app darf anfügen + lesen, aber NICHT ändern/löschen
-- (keine UPDATE/DELETE-Grants, keine UPDATE/DELETE-RLS-Policy). Transaktion mit
-- ROLLBACK — keine Spuren.
\set ON_ERROR_STOP on
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);

-- Anfügen ist erlaubt (id wird serverseitig erzeugt, GENERATED ALWAYS).
INSERT INTO audit_log (organization_id, user_id, entity, entity_id, action, summary)
VALUES ('11111111-1111-1111-1111-111111111111', NULL, 'test', 'x', 'test.action', 'Testeintrag');
DO $$ BEGIN RAISE NOTICE 'PASS AU1: Anfügen (INSERT) erlaubt'; END $$;

-- Lesen der eigenen Org ist erlaubt.
DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM audit_log WHERE entity='test';
    IF n < 1 THEN RAISE EXCEPTION 'FAIL AU2: eigener Eintrag nicht lesbar'; END IF;
    RAISE NOTICE 'PASS AU2: Lesen der eigenen Org erlaubt';
END $$;

-- Ändern und Löschen MÜSSEN scheitern (keine Grants → insufficient_privilege).
DO $$
BEGIN
    BEGIN
        UPDATE audit_log SET summary='manipuliert' WHERE entity='test';
        RAISE EXCEPTION 'FAIL AU3: UPDATE auf audit_log war erlaubt!';
    EXCEPTION WHEN insufficient_privilege THEN
        RAISE NOTICE 'PASS AU3: UPDATE verweigert (append-only)';
    END;
    BEGIN
        DELETE FROM audit_log WHERE entity='test';
        RAISE EXCEPTION 'FAIL AU4: DELETE auf audit_log war erlaubt!';
    EXCEPTION WHEN insufficient_privilege THEN
        RAISE NOTICE 'PASS AU4: DELETE verweigert (append-only)';
    END;
END $$;

ROLLBACK;
\echo '=== AUDIT-APPEND-ONLY-TEST: ALLE TESTS BESTANDEN ==='
