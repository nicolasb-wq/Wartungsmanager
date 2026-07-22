-- 022_defect_photo_binary.sql
-- Ansatz B (ADR-0022, kehrt ADR-0012 um): Mangelfoto BINÄR (bytea) statt Text-
-- Data-URL. Eigene Tabelle wie protocol_pdf (Blob im DB, mandanten-/RLS-gebunden,
-- vom Backup/DR abgedeckt). Prüfpunkt (Entwurf) und materialisierter Defect
-- referenzieren die Foto-Zeile per FK.
--
-- ADDITIV: die alten data_url-Spalten (021) bleiben vorerst bestehen, damit der
-- Übergang bruchfrei ist (Backend liest Binär bevorzugt, sonst data_url). Ein
-- späterer Cleanup entfernt die data_url-Spalten, sobald der Client nur noch
-- binär hochlädt.
CREATE TABLE protocol_photo (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid NOT NULL REFERENCES organization(id),
    bytes           bytea NOT NULL,
    content_type    text NOT NULL DEFAULT 'image/jpeg',
    created_at      timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE protocol_photo OWNER TO wm_migrator;

SELECT enable_rls('protocol_photo');
GRANT SELECT, INSERT, UPDATE, DELETE ON protocol_photo TO wm_app;

-- Entwurf am Prüfpunkt (draft-beschreibbar; nach Freeze blockt der Trigger das UPDATE).
ALTER TABLE protocol_item ADD COLUMN IF NOT EXISTS defect_photo_id uuid REFERENCES protocol_photo(id);
-- Materialisiert am Defect (beim Abschluss aus dem Entwurf übernommen).
ALTER TABLE defect         ADD COLUMN IF NOT EXISTS photo_id uuid REFERENCES protocol_photo(id);
