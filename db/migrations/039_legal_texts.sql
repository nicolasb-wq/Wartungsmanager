-- 039_legal_texts.sql
-- A3 (ADR-0068) — Rechtstexte des Betriebs: Impressum, Datenschutzerklärung, AGB.
-- Frei bearbeitbare Langtexte (admin-only in den Einstellungen). Impressum und
-- Datenschutz erscheinen zusätzlich auf der login-losen Kunden-Portalseite
-- (Terminverschiebung) — dort gehören sie rechtlich hin (TMG §5 / DSGVO).
--
-- Bewusst am `organization`-Datensatz (RLS-scoped, ein Betrieb = eine Zeile), wie die
-- Betriebsangaben (035): genau ein Satz Rechtstexte je Betrieb. Alle optional —
-- ein frisch registrierter Betrieb hat sie noch nicht.

ALTER TABLE organization
    ADD COLUMN legal_impressum    text,
    ADD COLUMN legal_datenschutz  text,
    ADD COLUMN legal_agb          text;
