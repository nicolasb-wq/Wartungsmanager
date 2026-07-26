-- 047_anonymize_cancel_contracts.sql
-- Review-Fix F2: Die DSGVO-Anonymisierung (zuletzt in 031 definiert) entstand VOR den Wartungsverträgen
-- (042) und ließ aktive Verträge unberührt. Folge: Der Abrechnungs-Job (P3) erzeugte weiter Rechnungen
-- gegen den gelöschten Kunden — Datenintegritäts- UND DSGVO-Problem (unvollständige Löschung).
--
-- Basis ist die AKTUELLE Definition aus 031 (inkl. Audit-Freitext-Redaktion aus 027 und der
-- Foto-Löschung je Wartung aus 031) — hier 1:1 übernommen und NUR um die Vertrags-Beendigung ergänzt.

CREATE OR REPLACE FUNCTION anonymize_customer(p_customer_id uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM customer WHERE id = p_customer_id) THEN
        RETURN false;   -- unbekannt oder fremde Org (RLS)
    END IF;

    PERFORM set_config('app.anonymizing', 'on', true);   -- LOCAL: nur diese Transaktion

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

    -- NEU (F2): aktive Wartungsverträge beenden — keine weitere automatische Abrechnung.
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

    PERFORM set_config('app.anonymizing', 'off', true);
    RETURN true;
END $$;
ALTER FUNCTION anonymize_customer(uuid) OWNER TO wm_migrator;
