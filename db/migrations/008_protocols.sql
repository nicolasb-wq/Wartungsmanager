-- 008_protocols.sql
-- AP 7.2/7.3: Protokoll, Prüfpunkte, Mängel + FREEZE-Garantie per Trigger.
-- Defense in Depth wie bei RLS: die API verweigert Änderungen an abgeschlossenen
-- Protokollen mit 409 — der Trigger garantiert es zusätzlich PHYSISCH.

CREATE TABLE protocol (
    id              uuid PRIMARY KEY,                -- CLIENT-generiert (Idempotency, AP 7.2)
    organization_id uuid NOT NULL REFERENCES organization(id),
    task_id         uuid NOT NULL REFERENCES maintenance_task(id),
    status          text NOT NULL DEFAULT 'draft' CHECK (status IN ('draft','completed')),
    content_hash    text,                            -- SHA-256, gesetzt beim Abschluss
    signer_name     text,
    customer_absent boolean NOT NULL DEFAULT false,
    started_at      timestamptz NOT NULL DEFAULT now(),
    completed_at    timestamptz
);
ALTER TABLE protocol OWNER TO wm_migrator;

CREATE TABLE protocol_item (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid NOT NULL REFERENCES organization(id),
    protocol_id     uuid NOT NULL REFERENCES protocol(id) ON DELETE CASCADE,
    position        int NOT NULL,
    label           text NOT NULL,
    item_type       text NOT NULL DEFAULT 'check' CHECK (item_type IN ('check','measurement','note')),
    result          text CHECK (result IN ('ok','defect','na')),
    measured_value  numeric,
    unit            text,
    note            text,
    UNIQUE (protocol_id, position)
);
ALTER TABLE protocol_item OWNER TO wm_migrator;

CREATE TABLE defect (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id     uuid NOT NULL REFERENCES organization(id),
    protocol_id         uuid NOT NULL REFERENCES protocol(id),
    protocol_item_id    uuid REFERENCES protocol_item(id),
    description         text NOT NULL,
    severity            text NOT NULL DEFAULT 'medium' CHECK (severity IN ('low','medium','high')),
    repair_recommended  boolean NOT NULL DEFAULT false,
    status              text NOT NULL DEFAULT 'open' CHECK (status IN ('open','quoted','done','dismissed')),
    created_at          timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE defect OWNER TO wm_migrator;

SELECT enable_rls('protocol');
SELECT enable_rls('protocol_item');
SELECT enable_rls('defect');
GRANT SELECT, INSERT, UPDATE, DELETE ON protocol, protocol_item, defect TO wm_app;

-- ---------------------------------------------------------------------------
-- FREEZE-Trigger (AP 7.3 DoD: "abgeschlossenes Protokoll ist unveränderbar")
-- ---------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION forbid_change_on_completed_protocol() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.status = 'completed' THEN
        RAISE EXCEPTION 'Protokoll % ist abgeschlossen und unveränderbar (Revisionsschutz).',
            OLD.id USING ERRCODE = 'raise_exception';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER trg_protocol_freeze
    BEFORE UPDATE OR DELETE ON protocol
    FOR EACH ROW EXECUTE FUNCTION forbid_change_on_completed_protocol();

CREATE OR REPLACE FUNCTION forbid_item_change_when_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE proto_status text; pid uuid;
BEGIN
    pid := COALESCE(NEW.protocol_id, OLD.protocol_id);
    SELECT status INTO proto_status FROM protocol WHERE id = pid;
    IF proto_status = 'completed' THEN
        RAISE EXCEPTION 'Prüfpunkte des abgeschlossenen Protokolls % sind eingefroren.', pid
            USING ERRCODE = 'raise_exception';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER trg_protocol_item_freeze
    BEFORE INSERT OR UPDATE OR DELETE ON protocol_item
    FOR EACH ROW EXECUTE FUNCTION forbid_item_change_when_frozen();
