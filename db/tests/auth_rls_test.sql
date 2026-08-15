-- auth_rls_test.sql — RLS-Isolationstest für refresh_token (HOWTO-Regel 2)
-- + Beweis der beiden Lookup-Policies aus 011. Läuft als wm_app.
BEGIN;
SELECT set_config('app.current_org', 'a1111111-1111-1111-1111-111111111111', true);
INSERT INTO organization (id, name) VALUES ('a1111111-1111-1111-1111-111111111111', 'Auth-Org A');
INSERT INTO app_user (id, organization_id, email, display_name, role) VALUES
 ('aaaa1111-0000-0000-0000-000000000001', 'a1111111-1111-1111-1111-111111111111', 'auth-a@test.de', 'User A', 'admin');
INSERT INTO refresh_token (id, organization_id, user_id, token_hash, expires_at) VALUES
 ('aaaa2222-0000-0000-0000-000000000001', 'a1111111-1111-1111-1111-111111111111',
  'aaaa1111-0000-0000-0000-000000000001', 'hash_org_a', now() + interval '30 days');
COMMIT;

BEGIN;
SELECT set_config('app.current_org', 'a2222222-2222-2222-2222-222222222222', true);
INSERT INTO organization (id, name) VALUES ('a2222222-2222-2222-2222-222222222222', 'Auth-Org B');
INSERT INTO app_user (id, organization_id, email, display_name, role) VALUES
 ('bbbb1111-0000-0000-0000-000000000001', 'a2222222-2222-2222-2222-222222222222', 'auth-b@test.de', 'User B', 'admin');

-- A1: Org B sieht die Refresh-Tokens von Org A NICHT
DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM refresh_token;
    IF n <> 0 THEN RAISE EXCEPTION 'FAIL A1: Org B sieht % fremde Refresh-Tokens', n; END IF;
    RAISE NOTICE 'PASS A1: refresh_token ist mandantenisoliert';
END $$;
COMMIT;

-- A2: Refresh-Lookup-Policy — ohne Tenant-Kontext, NUR über den Hash
BEGIN;
SELECT set_config('app.current_org', '00000000-0000-0000-0000-000000000000', true);
SELECT set_config('app.refresh_lookup', 'hash_org_a', true);
DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM refresh_token WHERE token_hash = 'hash_org_a';
    IF n <> 1 THEN RAISE EXCEPTION 'FAIL A2: Lookup-Policy liefert % statt 1', n; END IF;
    SELECT count(*) INTO n FROM refresh_token;
    IF n <> 1 THEN RAISE EXCEPTION 'FAIL A2b: Policy öffnet mehr als den einen Hash (%)', n; END IF;
    RAISE NOTICE 'PASS A2: refresh_token_lookup öffnet exakt eine Zeile';
END $$;
COMMIT;

-- A3: Login-Lookup-Policy — E-Mail-basiert, org-übergreifend, exakt eine Zeile
BEGIN;
SELECT set_config('app.current_org', '00000000-0000-0000-0000-000000000000', true);
SELECT set_config('app.login_email', 'auth-b@test.de', true);
DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM app_user;
    IF n <> 1 THEN RAISE EXCEPTION 'FAIL A3: login_email_lookup liefert % statt 1', n; END IF;
    RAISE NOTICE 'PASS A3: login_email_lookup öffnet exakt den einen User';
END $$;
COMMIT;

-- A4: Globale E-Mail-Eindeutigkeit — dieselbe Adresse in Org B scheitert
BEGIN;
SELECT set_config('app.current_org', 'a2222222-2222-2222-2222-222222222222', true);
DO $$
BEGIN
    BEGIN
        INSERT INTO app_user (organization_id, email, display_name, role) VALUES
         ('a2222222-2222-2222-2222-222222222222', 'auth-a@test.de', 'Dublette', 'office');
        RAISE EXCEPTION 'FAIL A4: E-Mail-Dublette wurde eingefügt';
    EXCEPTION WHEN unique_violation THEN
        RAISE NOTICE 'PASS A4: ux_app_user_email_global blockt Dubletten org-übergreifend';
    END;
END $$;
COMMIT;

-- A5 (Härtung 059): Im ECHTEN Mandanten-Kontext darf die Login-Lookup-Policy NICHT greifen.
-- Sonst könnte eine bereits authentifizierte Sitzung durch Setzen von app.login_email fremde
-- User (inkl. password_hash) org-übergreifend lesen. Die Policy ist jetzt an den Auth-Kontext
-- (Dummy-Org) gebunden ⇒ außerhalb inert. (Ohne 059 läge hier ein Cross-Tenant-Leck vor: n = 1.)
BEGIN;
SELECT set_config('app.current_org', 'a2222222-2222-2222-2222-222222222222', true);  -- echte Org B
SELECT set_config('app.login_email', 'auth-a@test.de', true);                        -- fremder User (Org A)
DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM app_user WHERE email = 'auth-a@test.de';
    IF n <> 0 THEN
        RAISE EXCEPTION 'FAIL A5: login_email_lookup öffnet im echten Mandanten-Kontext % fremde User (Cross-Tenant-Leck)', n;
    END IF;
    RAISE NOTICE 'PASS A5: login_email_lookup ist außerhalb des Auth-Kontexts inert';
END $$;
COMMIT;

-- A6 (Härtung 059): Gegenprobe — im Auth-Kontext (Dummy-Org) findet der Login-Lookup den User
-- weiterhin (der Auth-Fluss ist NICHT beschädigt).
BEGIN;
SELECT set_config('app.current_org', '00000000-0000-0000-0000-000000000000', true);
SELECT set_config('app.login_email', 'auth-a@test.de', true);
DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM app_user WHERE email = 'auth-a@test.de';
    IF n <> 1 THEN
        RAISE EXCEPTION 'FAIL A6: login_email_lookup findet im Auth-Kontext % statt 1 (Auth beschädigt)', n;
    END IF;
    RAISE NOTICE 'PASS A6: login_email_lookup funktioniert im Auth-Kontext unverändert';
END $$;
COMMIT;

\echo === AUTH-RLS-TEST: ALLE TESTS BESTANDEN ===
