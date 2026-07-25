-- 035_company_profile.sql
-- D1c (ADR-0062) — Absenderangaben des Betriebs für das Angebots-PDF (und später
-- Rechnungen): Anschrift, Kontakt und Steuer-Identität. Alle Felder optional — ein
-- frisch registrierter Betrieb hat sie noch nicht; das PDF zeigt nur, was gesetzt ist.
--
-- Bewusst am `organization`-Datensatz (RLS-scoped, ein Betrieb = eine Zeile), nicht als
-- eigene Tabelle: es ist genau ein Profil je Betrieb.

ALTER TABLE organization
    ADD COLUMN company_street       text,
    ADD COLUMN company_postal_code  text,
    ADD COLUMN company_city         text,
    ADD COLUMN company_phone        text,
    ADD COLUMN company_email        text,
    ADD COLUMN vat_id               text,   -- USt-IdNr.
    ADD COLUMN tax_number           text;   -- Steuernummer
