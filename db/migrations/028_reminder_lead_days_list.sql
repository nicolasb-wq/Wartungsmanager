-- 028_reminder_lead_days_list.sql
-- ADR-0048 — Staffel-Erinnerungen: statt EINER Vorlaufzahl eine LISTE von Vorlauf-
-- Tagen je Org (Standard 7, 2, 1). Der Erinnerungs-Planer feuert je Stufe genau eine
-- Mail (eigener Template-Name customer_reminder:N); der bestehende Dedup-Index
-- ux_notification_dedup (template, task, customer) trägt die Stufen bereits.
--
-- Die Alt-Spalte reminder_lead_days bleibt physisch erhalten (kein destruktiver Schritt);
-- der Planer nutzt ab jetzt die Liste. Element-Bereich (1..90) prüft die App-Schicht
-- (OrgSettingsService) — ein CHECK mit Subquery/unnest ist in PostgreSQL nicht erlaubt;
-- hier nur die Längen-/Non-NULL-Grenze im Datenmodell.

ALTER TABLE organization
    ADD COLUMN reminder_lead_days_list int[] NOT NULL DEFAULT '{7,2,1}';

ALTER TABLE organization
    ADD CONSTRAINT ck_reminder_lead_days_list_len CHECK (
        array_length(reminder_lead_days_list, 1) BETWEEN 1 AND 5
        AND array_position(reminder_lead_days_list, NULL) IS NULL
    );
