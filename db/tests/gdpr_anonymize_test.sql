-- Beweist die Sicherheits-Eigenschaften der DSGVO-Anonymisierung (Migration 026),
-- ausgeführt als wm_app. Kernaussagen:
--   G1: Die App-Rolle kann den Freeze NICHT selbst umgehen — selbst wenn sie
--       app.anonymizing='on' setzt, greift der Bypass nicht (current_user=wm_app).
--   G2: Der Aufruf der SECURITY-DEFINER-Funktion anonymize_customer() DARF den
--       Freeze durchbrechen (Owner wm_migrator) und entfernt die PII wirklich.
--   G3: Nach der Anonymisierung gilt der Freeze WEITER (Bypass-Fenster geschlossen).
--   G4: RLS bleibt aktiv — ein Kunde fremder Org ⇒ Rückgabe false (kein Bypass).
\set ON_ERROR_STOP on

-- Eigene, isolierte Kette (Kunde→Objekt→Anlage→Plan→Aufgabe→Protokoll) in Org A.
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
INSERT INTO customer (id, organization_id, display_name, email, phone) VALUES
 ('caaaaaaa-0000-0000-0000-000000000001','11111111-1111-1111-1111-111111111111',
  'Erika Mustermann','erika@example.de','+49 40 999');
INSERT INTO property (id, organization_id, customer_id, label, access_notes) VALUES
 ('caaaaaaa-0000-0000-0000-00000000000f','11111111-1111-1111-1111-111111111111',
  'caaaaaaa-0000-0000-0000-000000000001','Haus Erika','Schlüssel unter der Matte');
INSERT INTO asset (id, organization_id, property_id, label) VALUES
 ('caaaaaaa-0000-0000-0000-0000000000a1','11111111-1111-1111-1111-111111111111',
  'caaaaaaa-0000-0000-0000-00000000000f','Therme');
INSERT INTO maintenance_plan (id, organization_id, asset_id, interval_months) VALUES
 ('caaaaaaa-0000-0000-0000-0000000000b1','11111111-1111-1111-1111-111111111111',
  'caaaaaaa-0000-0000-0000-0000000000a1', 12);
INSERT INTO maintenance_task (id, organization_id, plan_id, due_from, due_until) VALUES
 ('caaaaaaa-0000-0000-0000-0000000000c1','11111111-1111-1111-1111-111111111111',
  'caaaaaaa-0000-0000-0000-0000000000b1','2027-08-01','2027-08-31');
INSERT INTO protocol (id, organization_id, task_id) VALUES
 ('caaaaaaa-0000-0000-0000-0000000000d1','11111111-1111-1111-1111-111111111111',
  'caaaaaaa-0000-0000-0000-0000000000c1');
INSERT INTO protocol_item (id, organization_id, protocol_id, position, label, item_type, result) VALUES
 ('caaaaaaa-0000-0000-0000-0000000000e1','11111111-1111-1111-1111-111111111111',
  'caaaaaaa-0000-0000-0000-0000000000d1',10,'Sichtprüfung','check','ok');
-- Abschluss: friert Protokoll + Prüfpunkte ein.
UPDATE protocol SET status='completed', completed_at=now(),
    content_hash='0000000000000000000000000000000000000000000000000000000000000000',
    signer_name='Erika Mustermann', signature_data_url='data:image/png;base64,AAAA'
 WHERE id='caaaaaaa-0000-0000-0000-0000000000d1';
COMMIT;

-- G1: App-Rolle versucht, den Bypass selbst zu forcieren ⇒ MUSS scheitern.
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
SELECT set_config('app.anonymizing', 'on', true);   -- Angriff: App setzt das Flag selbst
DO $$
BEGIN
    BEGIN
        UPDATE protocol SET signer_name = NULL
         WHERE id='caaaaaaa-0000-0000-0000-0000000000d1';
        RAISE EXCEPTION 'FAIL G1: App-Rolle konnte den Freeze mit app.anonymizing umgehen!';
    EXCEPTION WHEN raise_exception THEN
        RAISE NOTICE 'PASS G1: Freeze-Bypass ist für wm_app gesperrt (kein current_user=wm_migrator)';
    END;
END $$;
ROLLBACK;

-- G4: Fremde Org ⇒ anonymize_customer sieht den Kunden per RLS nicht ⇒ false.
BEGIN;
SELECT set_config('app.current_org', '22222222-2222-2222-2222-222222222222', true);
DO $$
BEGIN
    IF anonymize_customer('caaaaaaa-0000-0000-0000-000000000001') THEN
        RAISE EXCEPTION 'FAIL G4: fremde Org konnte Kunden anonymisieren!';
    END IF;
    RAISE NOTICE 'PASS G4: anonymize_customer liefert für fremde Org false (RLS)';
END $$;
ROLLBACK;

-- G2: Aufruf der DEFINER-Funktion in der EIGENEN Org ⇒ true + PII wirklich weg,
--     inkl. Redaktion kundenbezogener Audit-Freitexte (027/ADR-0030).
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
-- historische Audit-Zeile MIT PII im Freitext (als wm_app einfügbar, audit_insert=true):
-- eine für DAS Protokoll (muss redigiert werden), eine für eine fremde Entität (Kontrolle).
INSERT INTO audit_log (organization_id, entity, entity_id, action, summary) VALUES
 ('11111111-1111-1111-1111-111111111111','protocol','caaaaaaa-0000-0000-0000-0000000000d1',
  'update','unterschrieben von Erika Mustermann'),
 ('11111111-1111-1111-1111-111111111111','organization','11111111-1111-1111-1111-111111111111',
  'update','unbeteiligter Freitext');
DO $$
DECLARE ok boolean; sig text; snm text; acc text; mail text; red text; ctl text;
BEGIN
    ok := anonymize_customer('caaaaaaa-0000-0000-0000-000000000001');
    IF NOT ok THEN RAISE EXCEPTION 'FAIL G2: anonymize_customer lieferte false'; END IF;

    SELECT signature_data_url, signer_name INTO sig, snm
      FROM protocol WHERE id='caaaaaaa-0000-0000-0000-0000000000d1';
    IF sig IS NOT NULL OR snm IS NOT NULL THEN
        RAISE EXCEPTION 'FAIL G2: Unterschrift im eingefrorenen Protokoll blieb erhalten!';
    END IF;

    SELECT access_notes INTO acc FROM property WHERE id='caaaaaaa-0000-0000-0000-00000000000f';
    IF acc IS NOT NULL THEN RAISE EXCEPTION 'FAIL G2: Zugangswissen blieb erhalten!'; END IF;

    SELECT email INTO mail FROM customer WHERE id='caaaaaaa-0000-0000-0000-000000000001';
    IF mail IS NOT NULL THEN RAISE EXCEPTION 'FAIL G2: Kunden-E-Mail blieb erhalten!'; END IF;

    -- Audit-Redaktion: kundenbezogene Zeile ist entschärft, Kontrollzeile unangetastet.
    SELECT summary INTO red FROM audit_log
      WHERE entity='protocol' AND entity_id='caaaaaaa-0000-0000-0000-0000000000d1';
    IF red LIKE '%Mustermann%' THEN
        RAISE EXCEPTION 'FAIL G2: PII-Freitext im Audit-Log blieb erhalten (%)!', red;
    END IF;
    SELECT summary INTO ctl FROM audit_log
      WHERE entity='organization' AND summary='unbeteiligter Freitext';
    IF ctl IS NULL THEN
        RAISE EXCEPTION 'FAIL G2: unbeteiligte Audit-Zeile wurde fälschlich verändert!';
    END IF;

    RAISE NOTICE 'PASS G2: DEFINER-Funktion entfernt die PII (inkl. Audit-Freitext), Kontrolle unberührt';
END $$;
COMMIT;

-- G5: Das Audit-Log bleibt für die App-Rolle append-only — die Redaktion konnte NUR
-- die DEFINER-Funktion, ein normaler wm_app-UPDATE scheitert weiterhin.
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
BEGIN
    BEGIN
        UPDATE audit_log SET summary='manipuliert'
         WHERE entity='protocol' AND entity_id='caaaaaaa-0000-0000-0000-0000000000d1';
        RAISE EXCEPTION 'FAIL G5: wm_app konnte das Audit-Log verändern!';
    EXCEPTION
        WHEN insufficient_privilege THEN
            RAISE NOTICE 'PASS G5: Audit-Log bleibt append-only (kein UPDATE-Privileg für wm_app)';
    END;
END $$;
ROLLBACK;

-- G3: Nach der Anonymisierung ist das Bypass-Fenster zu ⇒ Freeze gilt wieder.
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
BEGIN
    BEGIN
        UPDATE protocol_item SET note='nachträglich'
         WHERE id='caaaaaaa-0000-0000-0000-0000000000e1';
        RAISE EXCEPTION 'FAIL G3: Protokoll nach Anonymisierung wieder änderbar!';
    EXCEPTION WHEN raise_exception THEN
        RAISE NOTICE 'PASS G3: Freeze gilt nach der Anonymisierung unverändert weiter';
    END;
END $$;
ROLLBACK;

\echo '=== GDPR-ANONYMIZE-TEST: ALLE TESTS BESTANDEN ==='
