-- 012_protocol_item_defect_draft.sql
-- B6 §6: Ein Prüfpunkt kann während der Wartung einen Mangel-ENTWURF tragen
-- (das Frontend-ProtocolItem hat ein eingebettetes `defect`-Objekt). Beim
-- Protokoll-Abschluss werden diese Entwürfe zu echten defect-Zeilen
-- materialisiert (Parität zum Mock: complete erzeugt die Verkaufschancen).
-- Die Felder liegen AM protocol_item (nicht in defect), damit sie Teil des
-- Freeze sind (008/009) und der Techniker sie bis zum Abschluss frei ändern kann.
ALTER TABLE protocol_item
    ADD COLUMN defect_description         text,
    ADD COLUMN defect_severity            text CHECK (defect_severity IN ('low','medium','high')),
    ADD COLUMN defect_repair_recommended  boolean NOT NULL DEFAULT false;
