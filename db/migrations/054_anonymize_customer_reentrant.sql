-- 054 — v2-Fund V2-5 (KRITISCH): Betriebslöschung stürzte ab, sobald ein Betrieb ≥2 Kunden hatte.
--
-- Ausgangslage: `anonymize_customer` (zuletzt in 047 definiert) legt je Aufruf eine
-- TEMP-Tabelle `_protos ON COMMIT DROP` an. `ON COMMIT DROP` verwirft sie erst beim COMMIT.
-- `anonymize_organization` (053) ruft `anonymize_customer` in EINER Schleife, also EINER
-- Transaktion, für JEDEN Kunden auf (eine plpgsql-Funktion kann nicht zwischendurch committen).
-- Der zweite Kunde trifft dieselbe `CREATE TEMP TABLE _protos` ⇒ Fehler 42P07
-- „relation \"_protos\" already exists", und die gesamte Löschtransaktion rollt zurück.
--
-- Folge: Jeder reale Betrieb (der praktisch immer mehr als einen Kunden hat) konnte NICHT
-- anonymisiert werden. Der Nachtjob (`RunDueOrgDeletionsAsync`) fing den Fehler, loggte
-- „übersprungen" und versuchte es Nacht für Nacht erneut — vergeblich. Die gesetzlich und per
-- Store-Richtlinie (Apple 5.1.1(v), Google User-Data) zugesagte Konto-/Betriebslöschung lief
-- damit NIE durch; Personendaten blieben unbegrenzt erhalten.
--
-- Nachgewiesen auf einer Wegwerf-DB: Org mit zwei Kunden, `SELECT anonymize_organization(org)`
-- ⇒ `ERROR: relation "_protos" already exists` (42P07) in `anonymize_customer` Zeile 9.
--
-- Fix: die Funktion re-entrant machen. `DROP TABLE IF EXISTS _protos;` als erste Anweisung räumt
-- eine eventuell aus dem vorigen Schleifendurchlauf noch offene Instanz weg, bevor neu angelegt
-- wird. Ansonsten 1:1 die Definition aus 047 (inkl. Vertrags-Beendigung F2 und Audit-Redaktion).
-- Idempotent und rückwärtskompatibel: Der Einzelaufruf `anonymize_customer` verhält sich
-- unverändert (dort war nie eine `_protos` offen); nur der Schleifenfall ist jetzt tragfähig.

CREATE OR REPLACE FUNCTION anonymize_customer(p_customer_id uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM customer WHERE id = p_customer_id) THEN
        RETURN false;   -- unbekannt oder fremde Org (RLS)
    END IF;

    PERFORM set_config('app.anonymizing', 'on', true);   -- LOCAL: nur diese Transaktion

    -- V2-5: aus einem vorherigen Schleifendurchlauf (anonymize_organization) kann in DERSELBEN
    -- Transaktion noch eine `_protos` offen sein — `ON COMMIT DROP` greift erst beim Commit.
    -- Erst wegräumen, dann neu anlegen.
    DROP TABLE IF EXISTS _protos;
    CREATE TEMP TABLE _protos ON COMMIT DROP AS
        SELECT proto.id
          FROM protocol proto
          JOIN maintenance_task t ON t.id = proto.task_id
          JOIN maintenance_plan pl ON pl.id = t.plan_id
          JOIN asset a ON a.id = pl.asset_id
          JOIN property pr ON pr.id = a.property_id
         WHERE pr.customer_id = p_customer_id;

    -- Bilddaten je Wartung entfernen (⑤: auch Fotos ohne Prüfpunkt) + gerendertes PDF.
    DELETE FROM protocol_photo WHERE protocol_id IN (SELECT id FROM _protos);
    DELETE FROM protocol_pdf   WHERE protocol_id IN (SELECT id FROM _protos);

    UPDATE protocol SET signer_name = NULL, signature_data_url = NULL
        WHERE id IN (SELECT id FROM _protos);
    UPDATE protocol_item SET note = NULL, defect_description = NULL
        WHERE protocol_id IN (SELECT id FROM _protos);
    UPDATE defect SET description = '(anonymisiert)'
        WHERE protocol_id IN (SELECT id FROM _protos);

    UPDATE property SET street = NULL, postal_code = NULL, city = NULL,
        access_notes = NULL, lat = NULL, lon = NULL
        WHERE customer_id = p_customer_id;
    UPDATE notification SET recipient_email = '(anonymisiert)'
        WHERE recipient_customer_id = p_customer_id;
    UPDATE customer SET
        display_name = 'Gelöschter Kunde', email = NULL, phone = NULL,
        street = NULL, postal_code = NULL, city = NULL, notes = NULL,
        email_consent = false, email_consent_at = NULL,
        deleted_at = COALESCE(deleted_at, now())
        WHERE id = p_customer_id;

    -- F2: aktive Wartungsverträge beenden — keine weitere automatische Abrechnung.
    UPDATE service_contract
        SET status = 'cancelled', next_invoice_on = NULL,
            cancelled_on = COALESCE(cancelled_on, now()::date),
            cancel_note = COALESCE(cancel_note, 'Kunde anonymisiert')
        WHERE customer_id = p_customer_id AND status = 'active';

    -- Audit-Freitext-Redaktion (027) — unverändert übernommen (nicht verlieren!).
    UPDATE audit_log SET summary = '(im Rahmen der DSGVO-Löschung entfernt)'
     WHERE summary <> ''
       AND ((entity = 'customer' AND entity_id = p_customer_id::text)
         OR (entity = 'protocol' AND entity_id IN (SELECT id::text FROM _protos))
         OR (entity = 'defect'   AND entity_id IN
                (SELECT d.id::text FROM defect d WHERE d.protocol_id IN (SELECT id FROM _protos))));

    -- Die TEMP-Tabelle explizit schließen, damit der nächste Schleifendurchlauf sie neu anlegen
    -- kann, ohne auf das `DROP TABLE IF EXISTS` oben angewiesen zu sein (doppelt hält besser).
    DROP TABLE IF EXISTS _protos;

    PERFORM set_config('app.anonymizing', 'off', true);
    RETURN true;
END $$;
ALTER FUNCTION anonymize_customer(uuid) OWNER TO wm_migrator;
