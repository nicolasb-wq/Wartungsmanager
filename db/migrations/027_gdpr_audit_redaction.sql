-- 027 — DSGVO: Audit-PII-Restrisiko schließen (ADR-0030).
-- ADR-0025 hatte als bewussten offenen Punkt notiert: das Audit-Log ist append-only
-- (REVOKE UPDATE/DELETE für wm_app), also blieben personenbezogene FREITEXTE in alten
-- audit_log.summary-Zeilen bei der Anonymisierung stehen (z. B. Unterzeichner-Name in
-- 'protocol.completed', Mangel-Freitext in 'defect.status_changed').
--
-- Lösung ohne Bruch der Integritätsgarantie: die Anonymisierung darf die kundenbezogenen
-- Summaries REDIGIEREN (Freitext → Platzhalter) — NUR im selben eng begrenzten Fenster
-- wie der Freeze-Bypass (026): current_user = wm_migrator UND app.anonymizing = 'on'.
-- Was WANN von WEM passierte (action/entity/entity_id/created_at/user_id) bleibt
-- unangetastet; nur der personenbezogene Freitext verschwindet. Die App-Rolle wm_app
-- kann weiterhin NICHT updaten (Privileg entzogen + Policy trifft nicht zu) — das Log
-- bleibt für den Normalbetrieb append-only.

-- UPDATE-Policy, die ausschließlich im Anonymisierungs-Fenster greift (org-gescopet).
DROP POLICY IF EXISTS audit_redact_on_anonymize ON audit_log;
CREATE POLICY audit_redact_on_anonymize ON audit_log FOR UPDATE
    USING (organization_id = current_setting('app.current_org')::uuid AND anonymizing_bypass())
    WITH CHECK (organization_id = current_setting('app.current_org')::uuid AND anonymizing_bypass());

-- anonymize_customer neu: unverändert wie 026, plus die Audit-Redaktion am Ende
-- (noch INNERHALB des Bypass-Fensters, vor dem Schließen).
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

    DELETE FROM protocol_photo WHERE protocol_item_id IN
        (SELECT pi.id FROM protocol_item pi WHERE pi.protocol_id IN (SELECT id FROM _protos));
    DELETE FROM protocol_pdf WHERE protocol_id IN (SELECT id FROM _protos);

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

    -- NEU (027): personenbezogene Freitexte in den kundenbezogenen Audit-Zeilen
    -- redigieren — Kunde selbst, seine Protokolle und seine Mängel. Struktur der
    -- Zeile (wer/was/wann) bleibt; nur der Freitext wird ersetzt.
    UPDATE audit_log SET summary = '(im Rahmen der DSGVO-Löschung entfernt)'
     WHERE summary <> ''
       AND ((entity = 'customer' AND entity_id = p_customer_id::text)
         OR (entity = 'protocol' AND entity_id IN (SELECT id::text FROM _protos))
         OR (entity = 'defect'   AND entity_id IN
                (SELECT d.id::text FROM defect d WHERE d.protocol_id IN (SELECT id FROM _protos))));

    PERFORM set_config('app.anonymizing', 'off', true);   -- Bypass-Fenster sofort schließen
    RETURN true;
END $$;

ALTER FUNCTION anonymize_customer(uuid) OWNER TO wm_migrator;
