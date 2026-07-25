-- 040_dunning.sql
-- Mahnwesen (ADR-0070) — manuell ausgelöstes, mehrstufiges Mahnen überfälliger Rechnungen
-- (Status „gestellt" und Fälligkeit überschritten). Stufen:
--   0 = nicht gemahnt · 1 = Zahlungserinnerung · 2 = 1. Mahnung · 3 = 2. Mahnung.
-- Die Zahlungserinnerung (Stufe 1) ist gebührenfrei; ab der 1. Mahnung fällt je Stufe die
-- am Betrieb hinterlegte Mahngebühr an (deterministisch: max(0, Stufe-1) × Gebühr). Geld in
-- GANZZAHLIGEN CENT. Hinweis (kein Rechtsrat): Höhe der Mahngebühr/Verzugszinsen ist eine
-- fachliche/rechtliche Entscheidung des Betriebs — hier nur konfigurierbar, gebührenfrei startend.

-- Mahngebühr je Mahnstufe am Betrieb (Standard 5,00 €). 0 ⇒ Betrieb mahnt gebührenfrei.
ALTER TABLE organization
    ADD COLUMN reminder_fee_cents int NOT NULL DEFAULT 500 CHECK (reminder_fee_cents >= 0);

-- Mahnstand je Rechnung: erreichte Stufe, Datum der letzten Mahnung, aktuell fällige Gebühr.
ALTER TABLE invoice
    ADD COLUMN reminder_level     int  NOT NULL DEFAULT 0 CHECK (reminder_level BETWEEN 0 AND 3),
    ADD COLUMN last_reminded_on   date,
    ADD COLUMN reminder_fee_cents int  NOT NULL DEFAULT 0 CHECK (reminder_fee_cents >= 0);
