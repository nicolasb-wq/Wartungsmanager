-- 026 — DSGVO-Anonymisierung eines Kunden (Recht auf Vergessenwerden).
-- Nutzerentscheidung „Anonymisieren": PII wird unwiederbringlich überschrieben/
-- entfernt, die technische Struktur (Protokolle, Zeitpunkte, Audit-Spur) bleibt —
-- so bleiben Revisionssicherheit + Aufbewahrung gewahrt (ADR-0025).
--
-- Kern-Herausforderung: abgeschlossene Protokolle/Prüfpunkte/Fotos sind durch die
-- Freeze-Trigger (008/009/025) gegen UPDATE/DELETE gesperrt. Wir führen einen ENG
-- BEGRENZTEN Bypass ein: die Trigger lassen die Änderung NUR durch, wenn
--   current_setting('app.anonymizing') = 'on'  UND  current_user = 'wm_migrator'.
-- Beides trifft AUSSCHLIESSLICH innerhalb der SECURITY-DEFINER-Funktion
-- anonymize_customer() zu (Owner wm_migrator). Die App-Rolle wm_app kann den Freeze
-- also weiterhin NICHT brechen — selbst wenn sie app.anonymizing selbst setzt, ist
-- ihr current_user wm_app ⇒ kein Bypass. Verteidigung in der Tiefe bleibt bestehen.

-- Helfer: die Bypass-Bedingung an EINER Stelle.
CREATE OR REPLACE FUNCTION anonymizing_bypass() RETURNS boolean
LANGUAGE sql STABLE AS $$
    SELECT current_setting('app.anonymizing', true) = 'on' AND current_user = 'wm_migrator'
$$;

-- Freeze-Trigger neu, jeweils mit „… AND NOT anonymizing_bypass()".
CREATE OR REPLACE FUNCTION forbid_change_on_completed_protocol() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.status = 'completed' AND NOT anonymizing_bypass() THEN
        RAISE EXCEPTION 'Protokoll % ist abgeschlossen und unveränderbar (Revisionsschutz).',
            OLD.id USING ERRCODE = 'raise_exception';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION forbid_item_change_when_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE proto_status text; pid uuid;
BEGIN
    pid := COALESCE(NEW.protocol_id, OLD.protocol_id);
    SELECT status INTO proto_status FROM protocol WHERE id = pid FOR SHARE;
    IF proto_status IS NULL THEN
        RAISE EXCEPTION 'Protokoll % existiert nicht (oder fremde Org).', pid;
    END IF;
    IF proto_status = 'completed' AND NOT anonymizing_bypass() THEN
        RAISE EXCEPTION 'Prüfpunkte des abgeschlossenen Protokolls % sind eingefroren.', pid
            USING ERRCODE = 'raise_exception';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;

CREATE OR REPLACE FUNCTION forbid_photo_change_when_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE proto_status text; iid uuid;
BEGIN
    iid := COALESCE(NEW.protocol_item_id, OLD.protocol_item_id);
    IF iid IS NOT NULL THEN
        SELECT p.status INTO proto_status
          FROM protocol_item i JOIN protocol p ON p.id = i.protocol_id
         WHERE i.id = iid;
        IF proto_status = 'completed' AND NOT anonymizing_bypass() THEN
            RAISE EXCEPTION 'Fotos des abgeschlossenen Protokolls (Prüfpunkt %) sind eingefroren.', iid
                USING ERRCODE = 'raise_exception';
        END IF;
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;

-- Die Anonymisierungs-Funktion. SECURITY DEFINER (Owner wm_migrator) ⇒ der Bypass
-- greift NUR hier. RLS bleibt aktiv (FORCE RLS + app.current_org aus der aufrufenden
-- Transaktion) ⇒ nur Kunden der aktuellen Org sind sichtbar/änderbar. Gibt true
-- zurück, wenn ein Kunde gefunden + anonymisiert wurde, sonst false (⇒ 404).
CREATE OR REPLACE FUNCTION anonymize_customer(p_customer_id uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM customer WHERE id = p_customer_id) THEN
        RETURN false;   -- unbekannt oder fremde Org (RLS)
    END IF;

    PERFORM set_config('app.anonymizing', 'on', true);   -- LOCAL: nur diese Transaktion

    -- Protokolle dieses Kunden über die Kette (Kunde→Objekt→Anlage→Plan→Aufgabe→Protokoll).
    CREATE TEMP TABLE _protos ON COMMIT DROP AS
        SELECT proto.id
          FROM protocol proto
          JOIN maintenance_task t ON t.id = proto.task_id
          JOIN maintenance_plan pl ON pl.id = t.plan_id
          JOIN asset a ON a.id = pl.asset_id
          JOIN property pr ON pr.id = a.property_id
         WHERE pr.customer_id = p_customer_id;

    -- Bilddaten + gerendertes PDF entfernen (enthalten gebündelte PII).
    DELETE FROM protocol_photo WHERE protocol_item_id IN
        (SELECT pi.id FROM protocol_item pi WHERE pi.protocol_id IN (SELECT id FROM _protos));
    DELETE FROM protocol_pdf WHERE protocol_id IN (SELECT id FROM _protos);

    -- Protokoll-PII maskieren (Struktur/Hash-Zeile bleibt, Unterschrift + Freitext weg).
    UPDATE protocol SET signer_name = NULL, signature_data_url = NULL
        WHERE id IN (SELECT id FROM _protos);
    UPDATE protocol_item SET note = NULL, defect_description = NULL
        WHERE protocol_id IN (SELECT id FROM _protos);
    UPDATE defect SET description = '(anonymisiert)'
        WHERE protocol_id IN (SELECT id FROM _protos);

    -- Objekte + Versandjournal + Kunde maskieren (nicht frozen).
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

    PERFORM set_config('app.anonymizing', 'off', true);   -- Bypass-Fenster sofort schließen
    RETURN true;
END $$;

ALTER FUNCTION anonymize_customer(uuid) OWNER TO wm_migrator;
ALTER FUNCTION anonymizing_bypass() OWNER TO wm_migrator;
-- Die App darf die Anonymisierung ANSTOSSEN (Endpoint admin-gated); den Freeze-
-- Bypass trägt allein die DEFINER-Funktion, nicht die App-Rolle.
GRANT EXECUTE ON FUNCTION anonymize_customer(uuid) TO wm_app;
