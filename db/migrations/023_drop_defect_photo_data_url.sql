-- 023_drop_defect_photo_data_url.sql
-- ADR-0022-Cleanup: der Binär-Weg (protocol_photo, 022) ist durchgängig bewiesen
-- (Backend/online/offline), und der Client schreibt seit L2 nur noch binär. Die
-- data-URL-Foto-Spalten (021) entfallen. Vor dem Piloten — es gibt keine Alt-Foto-
-- Daten. Die UNTERSCHRIFT bleibt data-URL und ist davon NICHT betroffen.
ALTER TABLE protocol_item DROP COLUMN IF EXISTS defect_photo_data_url;
ALTER TABLE defect         DROP COLUMN IF EXISTS photo_data_url;
