-- 021_defect_photo.sql
-- Cross-Audit-Fix (K1): Der Techniker fotografiert einen Mangel, das Frontend
-- Entscheidung dokumentiert in docs/decisions/ADR-0012-mangelfoto-data-url.md
-- schickt die Foto-Data-URL im Item-Patch — bisher verwarf das Backend sie still
-- (DefectDto lieferte immer null, keine Spalte). Der PDF-Renderer hat aber bereits
-- einen Foto-Slot. Wir schließen das Feature: das Foto reist als Data-URL, wird im
-- Entwurf am protocol_item gespeichert (wie die übrigen Mangel-Entwurfsfelder aus
-- 012) und beim Abschluss in den materialisierten defect-Datensatz übernommen
-- (den der PDF-Renderer liest).
ALTER TABLE protocol_item ADD COLUMN IF NOT EXISTS defect_photo_data_url text;
ALTER TABLE defect         ADD COLUMN IF NOT EXISTS photo_data_url text;
