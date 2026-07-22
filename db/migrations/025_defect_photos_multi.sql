-- 025 — Mehrere Fotos je Mangel (erweitert ADR-0022 von 1 auf N).
-- FK-Richtung umgedreht: statt EINER Foto-Ref am Prüfpunkt/Defect trägt jede
-- protocol_photo-Zeile jetzt ihren Prüfpunkt (protocol_item_id) ⇒ viele Fotos je
-- Prüfpunkt. Der Defect teilt sich den Prüfpunkt (defect.protocol_item_id), also
-- braucht es KEINE zusätzliche defect_id-Spalte — PDF/DTO laden die Fotos je
-- Prüfpunkt. Vor dem Piloten gibt es keine Alt-Foto-Daten; der Backfill ist nur
-- der Vollständigkeit halber da.

ALTER TABLE protocol_photo ADD COLUMN protocol_item_id uuid REFERENCES protocol_item(id) ON DELETE CASCADE;

-- Bestehende Einzelfotos in die neue Richtung überführen (Entwurf-Ref am Item).
UPDATE protocol_photo ph SET protocol_item_id = i.id
  FROM protocol_item i WHERE i.defect_photo_id = ph.id AND ph.protocol_item_id IS NULL;

-- Die alten Einzel-FKs entfallen (der Prüfpunkt-Rückverweis ersetzt sie).
ALTER TABLE protocol_item DROP COLUMN defect_photo_id;
ALTER TABLE defect         DROP COLUMN photo_id;

CREATE INDEX ix_protocol_photo_item ON protocol_photo (protocol_item_id);

-- FREEZE für Fotos: nach dem Flip ist Foto-Hinzufügen ein reiner INSERT in
-- protocol_photo (kein Item-UPDATE mehr), der Item-Freeze-Trigger (008) griffe also
-- NICHT. Eigener Trigger: INSERT/UPDATE/DELETE eines Fotos ist verboten, sobald das
-- zugehörige Protokoll abgeschlossen ist (Revisionsschutz, Parität zum Item-Freeze).
CREATE OR REPLACE FUNCTION forbid_photo_change_when_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE proto_status text; iid uuid;
BEGIN
    iid := COALESCE(NEW.protocol_item_id, OLD.protocol_item_id);
    IF iid IS NOT NULL THEN
        SELECT p.status INTO proto_status
          FROM protocol_item i JOIN protocol p ON p.id = i.protocol_id
         WHERE i.id = iid;
        IF proto_status = 'completed' THEN
            RAISE EXCEPTION 'Fotos des abgeschlossenen Protokolls (Prüfpunkt %) sind eingefroren.', iid
                USING ERRCODE = 'raise_exception';
        END IF;
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;

CREATE TRIGGER trg_protocol_photo_freeze
    BEFORE INSERT OR UPDATE OR DELETE ON protocol_photo
    FOR EACH ROW EXECUTE FUNCTION forbid_photo_change_when_frozen();
