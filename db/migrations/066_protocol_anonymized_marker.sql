-- 066 — Rechtmäßige DSGVO-Löschung darf nicht wie Manipulation aussehen.
--
-- Befund (an der Revisionsprüfung aus 065 aufgefallen): `anonymize_customer` löscht auf
-- ABGESCHLOSSENEN Protokollen bewusst Inhalte — Unterzeichner, Unterschrift, Notizen,
-- Mangeltexte, sämtliche Fotos. Das ist gesetzlich gefordert und läuft über den
-- ausdrücklichen Freeze-Bypass (`anonymizing_bypass()`). Danach kann der content_hash
-- naturgemäß nicht mehr passen.
--
-- Ohne Markierung meldete die neue Prüfung für jedes solche Protokoll „der Inhalt wurde
-- nach dem Abschluss verändert" — also einen Manipulationsverdacht gegen eine
-- rechtmäßige, vom Betreiber selbst ausgelöste Löschung. Eine Revisionsprüfung, die
-- falsch beschuldigt, ist schlimmer als keine.
--
-- Deshalb: die Anonymisierung hinterlässt eine Spur. Die Prüfung meldet dann „anonymisiert"
-- statt „manipuliert" — der Nachweis gilt nicht mehr, und der Grund steht dabei.
-- Der Zeitstempel selbst ist kein Personenbezug (er sagt WANN gelöscht wurde, nicht WER war).

ALTER TABLE protocol
    ADD COLUMN IF NOT EXISTS anonymized_at timestamptz;

COMMENT ON COLUMN protocol.anonymized_at IS
    'Gesetzt von anonymize_customer: ab hier ist der content_hash rechtmaessig entwertet. '
    'Die Revisionspruefung meldet "anonymisiert" statt "manipuliert".';

-- Identisch zu 054, ERGÄNZT um die Markierung im selben UPDATE (der Freeze-Bypass ist
-- hier ohnehin schon aktiv). COALESCE: eine erneute Anonymisierung (re-entrant, 054)
-- überschreibt den ersten Zeitpunkt nicht.
CREATE OR REPLACE FUNCTION anonymize_customer(p_customer_id uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM customer WHERE id = p_customer_id) THEN
        RETURN false;   -- unbekannt oder fremde Org (RLS)
    END IF;

    PERFORM set_config('app.anonymizing', 'on', true);   -- LOCAL: nur diese Transaktion

    -- V2-5: aus einem vorherigen Schleifendurchlauf (anonymize_organization) kann in DERSELBEN
    -- Transaktion noch eine `_protos` offen sein — `ON COMMIT DROP` greift erst beim Commit.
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

    UPDATE protocol SET signer_name = NULL, signature_data_url = NULL,
        anonymized_at = COALESCE(anonymized_at, now())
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

    DROP TABLE IF EXISTS _protos;

    PERFORM set_config('app.anonymizing', 'off', true);
    RETURN true;
END $$;
ALTER FUNCTION anonymize_customer(uuid) OWNER TO wm_migrator;
