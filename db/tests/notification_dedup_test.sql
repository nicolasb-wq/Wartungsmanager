-- Beweist die zwei DB-Netze der Erinnerungs-Engine (läuft als wm_app):
-- 1) Unique-Index verhindert doppelte externe Erinnerung physisch
-- 2) notification unterliegt der RLS-Mandantentrennung
\set ON_ERROR_STOP on

BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);

-- Minimaldaten: Objekt → Anlage → Plan → Aufgabe für Org A (aus rls_isolation_test vorhanden)
INSERT INTO property (id, organization_id, customer_id, label) VALUES
 ('aaaaaaaa-0000-0000-0000-00000000000f','11111111-1111-1111-1111-111111111111',
  'aaaaaaaa-0000-0000-0000-000000000001','Haus Kunde A');
INSERT INTO asset (id, organization_id, property_id, label) VALUES
 ('aaaaaaaa-0000-0000-0000-0000000000a1','11111111-1111-1111-1111-111111111111',
  'aaaaaaaa-0000-0000-0000-00000000000f','Gastherme Keller');
INSERT INTO maintenance_plan (id, organization_id, asset_id, interval_months) VALUES
 ('aaaaaaaa-0000-0000-0000-0000000000b1','11111111-1111-1111-1111-111111111111',
  'aaaaaaaa-0000-0000-0000-0000000000a1', 12);
INSERT INTO maintenance_task (id, organization_id, plan_id, due_from, due_until) VALUES
 ('aaaaaaaa-0000-0000-0000-0000000000c1','11111111-1111-1111-1111-111111111111',
  'aaaaaaaa-0000-0000-0000-0000000000b1','2026-08-01','2026-08-31');

INSERT INTO notification (organization_id, template, related_task_id,
                          recipient_customer_id, recipient_email, is_external)
VALUES ('11111111-1111-1111-1111-111111111111','customer_reminder',
        'aaaaaaaa-0000-0000-0000-0000000000c1',
        'aaaaaaaa-0000-0000-0000-000000000001','kunde-a@mail.de', true);
COMMIT;

-- TEST D1: exakt dieselbe Erinnerung nochmal ⇒ MUSS an unique_violation scheitern
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
BEGIN
    BEGIN
        INSERT INTO notification (organization_id, template, related_task_id,
                                  recipient_customer_id, recipient_email, is_external)
        VALUES ('11111111-1111-1111-1111-111111111111','customer_reminder',
                'aaaaaaaa-0000-0000-0000-0000000000c1',
                'aaaaaaaa-0000-0000-0000-000000000001','kunde-a@mail.de', true);
        RAISE EXCEPTION 'FAIL D1: doppelte externe Erinnerung wurde NICHT verhindert!';
    EXCEPTION WHEN unique_violation THEN
        RAISE NOTICE 'PASS D1: Dedup-Index verhindert Doppel-Erinnerung physisch';
    END;
END $$;
ROLLBACK;

-- TEST D2: interne Mails (is_external=false) dürfen mehrfach existieren (partieller Index)
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
INSERT INTO notification (organization_id, template, recipient_email, is_external)
VALUES ('11111111-1111-1111-1111-111111111111','weekly_digest','betrieb-a@mail.de', false),
       ('11111111-1111-1111-1111-111111111111','weekly_digest','betrieb-a@mail.de', false);
DO $$ BEGIN RAISE NOTICE 'PASS D2: interne Mails vom Dedup-Index unberührt'; END $$;
COMMIT;

-- TEST D3: Org B sieht das Versandjournal von Org A nicht (RLS)
BEGIN;
SELECT set_config('app.current_org', '22222222-2222-2222-2222-222222222222', true);
DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM notification;
    IF n <> 0 THEN RAISE EXCEPTION 'FAIL D3: Org B sieht % fremde Notifications!', n; END IF;
    RAISE NOTICE 'PASS D3: Versandjournal ist mandantengetrennt';
END $$;
COMMIT;

-- TEST D4 (Härtung 060): Das Versandjournal ist append-only für wm_app — DELETE ist entzogen.
-- Nachweis/Retry-Journal und der Dedup-Schutz dürfen nicht durch Löschen umgangen werden.
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
BEGIN
    BEGIN
        DELETE FROM notification;
        RAISE EXCEPTION 'FAIL D4: wm_app durfte notification LÖSCHEN (append-only verletzt)';
    EXCEPTION WHEN insufficient_privilege THEN
        RAISE NOTICE 'PASS D4: DELETE auf notification ist für wm_app entzogen';
    END;
END $$;
ROLLBACK;

-- TEST D5 (Migration 063): Wiederanlauf des zweiphasigen Versands.
-- Eine Zeile, die ein ABGESTÜRZTER Sendelauf auf 'sending' stehen ließ, muss zurückholbar sein —
-- sonst wird sie nie gesendet (die Sende-Abfrage zieht nur 'queued') und wegen des
-- statusunabhängigen Dedup-Index auch nie neu geplant: stiller Totalverlust.
-- Die Frist unterscheidet „abgestürzt" von „läuft gerade" (paralleler Lauf).
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
DECLARE
    ziel uuid;
    zurueckgeholt int;
    zustand text;
BEGIN
    SELECT id INTO ziel FROM notification
     WHERE is_external AND template = 'customer_reminder' LIMIT 1;
    IF ziel IS NULL THEN RAISE EXCEPTION 'FAIL D5: Testdatensatz fehlt'; END IF;

    -- (a) Abgestürzter Lauf: beansprucht, Beanspruchung liegt lange zurück ⇒ MUSS zurückkommen.
    UPDATE notification SET status = 'sending', claimed_at = now() - interval '2 hours'
     WHERE id = ziel;
    UPDATE notification SET status = 'queued', claimed_at = NULL
     WHERE is_external AND status = 'sending'
       AND (claimed_at IS NULL OR claimed_at < now() - interval '30 minutes');
    GET DIAGNOSTICS zurueckgeholt = ROW_COUNT;
    SELECT status INTO zustand FROM notification WHERE id = ziel;
    IF zurueckgeholt < 1 OR zustand <> 'queued' THEN
        RAISE EXCEPTION 'FAIL D5a: hängengebliebene Erinnerung wurde NICHT zurückgeholt (Status %)', zustand;
    END IF;
    RAISE NOTICE 'PASS D5a: abgestürzter Sendelauf wird zurückgeholt (kein stiller Verlust)';

    -- (b) Laufender Versand: frisch beansprucht ⇒ darf NICHT angefasst werden (sonst Dublette).
    UPDATE notification SET status = 'sending', claimed_at = now() WHERE id = ziel;
    UPDATE notification SET status = 'queued', claimed_at = NULL
     WHERE is_external AND status = 'sending'
       AND (claimed_at IS NULL OR claimed_at < now() - interval '30 minutes');
    SELECT status INTO zustand FROM notification WHERE id = ziel;
    IF zustand <> 'sending' THEN
        RAISE EXCEPTION 'FAIL D5b: laufender Versand wurde zurückgeholt ⇒ Dublette droht (Status %)', zustand;
    END IF;
    RAISE NOTICE 'PASS D5b: parallel laufender Versand bleibt unangetastet';
END $$;
ROLLBACK;

\echo '=== NOTIFICATION-DEDUP-TEST: ALLE TESTS BESTANDEN ==='
