-- 031_protocol_photo_assign.sql
-- ADR-0053 (Etappe ⑤) — Foto vor Ort der WARTUNG zuordnen, optional an ein TEIL:
--   * an einen Prüfpunkt (protocol_item_id, existiert seit 025) — „Teil aus der Liste", ODER
--   * an ein freies Teil (part_label), ODER
--   * gar kein Teil (nur die Wartung).
-- Bisher trug protocol_photo NUR protocol_item_id (Mangelfoto am Prüfpunkt). Für Fotos
-- OHNE Prüfpunkt braucht es die Wartung direkt ⇒ neue Spalte protocol_id.
ALTER TABLE protocol_photo ADD COLUMN protocol_id uuid REFERENCES protocol(id) ON DELETE CASCADE;
ALTER TABLE protocol_photo ADD COLUMN part_label  text;

-- Backfill: die Wartung des Prüfpunkts übernehmen (alle Alt-Fotos hängen an einem Prüfpunkt).
UPDATE protocol_photo ph SET protocol_id = i.protocol_id
  FROM protocol_item i WHERE ph.protocol_item_id = i.id AND ph.protocol_id IS NULL;
ALTER TABLE protocol_photo ALTER COLUMN protocol_id SET NOT NULL;

CREATE INDEX ix_protocol_photo_protocol ON protocol_photo (protocol_id, created_at);

-- Freeze-Trigger (025/026) auf protocol_id umstellen: deckt jetzt auch Wartungs-Fotos OHNE
-- Prüfpunkt ab (der alte prüfte den Freeze-Zustand nur über protocol_item_id, hätte also
-- item-lose Fotos nicht geschützt). Der DSGVO-Bypass (026, anonymizing_bypass) BLEIBT
-- erhalten — sonst könnte die Anonymisierung eingefrorene Fotos nicht mehr entfernen.
CREATE OR REPLACE FUNCTION forbid_photo_change_when_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE proto_status text;
BEGIN
    SELECT status INTO proto_status FROM protocol WHERE id = COALESCE(NEW.protocol_id, OLD.protocol_id);
    IF proto_status = 'completed' AND NOT anonymizing_bypass() THEN
        RAISE EXCEPTION 'Fotos des abgeschlossenen Protokolls sind eingefroren.'
            USING ERRCODE = 'raise_exception';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;

-- Anonymisierung (026) muss jetzt AUCH Wartungs-Fotos OHNE Prüfpunkt entfernen (sie
-- können PII enthalten). Da jedes Foto nun protocol_id trägt, löschen wir je Wartung
-- statt je Prüfpunkt — deckt item-gebundene UND item-lose Fotos ab. Rest unverändert.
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
