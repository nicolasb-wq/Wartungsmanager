-- 033_weekly_capacity.sql
-- C2 (ADR-0057) — Auslastung gegen eine SOLL-KAPAZITÄT (Termine pro Woche).
-- Nutzerwahl: „pro Techniker mit Standardwert". Also ein org-weiter Standard, den
-- jeder Techniker überschreiben kann (leer ⇒ Standard gilt).
--
-- Effektive Kapazität eines Technikers = weekly_capacity (falls gesetzt) ODER der
-- org-weite default_weekly_capacity. Die Auslastung „dieser Woche" ist die Zahl der
-- in den nächsten 7 Tagen geplanten Termine relativ zu dieser Kapazität.
ALTER TABLE organization
    ADD COLUMN default_weekly_capacity int NOT NULL DEFAULT 15
        CHECK (default_weekly_capacity BETWEEN 1 AND 200);

ALTER TABLE app_user
    ADD COLUMN weekly_capacity int
        CHECK (weekly_capacity IS NULL OR weekly_capacity BETWEEN 1 AND 200);
