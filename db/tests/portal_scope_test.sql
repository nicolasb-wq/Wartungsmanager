-- portal_scope_test.sql — restriktive Portal-Kunde-Begrenzung (Migration 061). Läuft als wm_app.
-- Eine Org mit ZWEI Kunden + je einer gestellten Rechnung. Ohne app.current_customer (Büro/Admin)
-- sind beide sichtbar (Policy inert); mit app.current_customer = Kunde 1 nur Kunde 1 und dessen
-- Rechnung. Beweist die DB-seitige Verstärkung der app-seitigen Portal-Begrenzung.

BEGIN;
SELECT set_config('app.current_org', 'c1111111-1111-1111-1111-111111111111', true);
INSERT INTO organization (id, name) VALUES ('c1111111-1111-1111-1111-111111111111', 'Portal-Org');
INSERT INTO customer (id, organization_id, display_name) VALUES
 ('cccc0001-0000-0000-0000-000000000001', 'c1111111-1111-1111-1111-111111111111', 'Portal-Kunde 1'),
 ('cccc0002-0000-0000-0000-000000000002', 'c1111111-1111-1111-1111-111111111111', 'Portal-Kunde 2');
INSERT INTO invoice (id, organization_id, customer_id, tax_rate_percent, status, number, issued_on) VALUES
 ('dddd0001-0000-0000-0000-000000000001', 'c1111111-1111-1111-1111-111111111111',
  'cccc0001-0000-0000-0000-000000000001', 19, 'issued', 1, current_date),
 ('dddd0002-0000-0000-0000-000000000002', 'c1111111-1111-1111-1111-111111111111',
  'cccc0002-0000-0000-0000-000000000002', 19, 'issued', 2, current_date);
COMMIT;

-- P1: Büro (kein app.current_customer) — die restriktive Policy ist inert, beide sichtbar.
BEGIN;
SELECT set_config('app.current_org', 'c1111111-1111-1111-1111-111111111111', true);
DO $$
DECLARE nc int; ni int;
BEGIN
    SELECT count(*) INTO nc FROM customer;
    SELECT count(*) INTO ni FROM invoice;
    IF nc <> 2 OR ni <> 2 THEN
        RAISE EXCEPTION 'FAIL P1: Büro sieht % Kunden / % Rechnungen (erwartet 2/2)', nc, ni;
    END IF;
    RAISE NOTICE 'PASS P1: ohne current_customer ist portal_customer_scope inert (Büro sieht alles)';
END $$;
COMMIT;

-- P2: Portal-Kunde 1 (app.current_customer gesetzt) — sieht NUR sich selbst + die eigene Rechnung.
BEGIN;
SELECT set_config('app.current_org', 'c1111111-1111-1111-1111-111111111111', true);
SELECT set_config('app.current_customer', 'cccc0001-0000-0000-0000-000000000001', true);
DO $$
DECLARE nc int; ni int; fremd int;
BEGIN
    SELECT count(*) INTO nc FROM customer;
    IF nc <> 1 THEN RAISE EXCEPTION 'FAIL P2: Kunde sieht % Kundendatensätze (erwartet 1)', nc; END IF;
    SELECT count(*) INTO fremd FROM customer WHERE id = 'cccc0002-0000-0000-0000-000000000002';
    IF fremd <> 0 THEN RAISE EXCEPTION 'FAIL P2: fremder Kundendatensatz sichtbar (Cross-Customer-Leck)'; END IF;

    SELECT count(*) INTO ni FROM invoice;
    IF ni <> 1 THEN RAISE EXCEPTION 'FAIL P2: Kunde sieht % Rechnungen (erwartet 1)', ni; END IF;
    SELECT count(*) INTO fremd FROM invoice WHERE customer_id = 'cccc0002-0000-0000-0000-000000000002';
    IF fremd <> 0 THEN RAISE EXCEPTION 'FAIL P2: fremde Rechnung sichtbar (Cross-Customer-Leck)'; END IF;

    RAISE NOTICE 'PASS P2: Portal-Kunde sieht ausschließlich eigene Kunden-/Rechnungsdaten';
END $$;
COMMIT;

\echo '=== PORTAL-SCOPE-TEST: ALLE TESTS BESTANDEN ==='
