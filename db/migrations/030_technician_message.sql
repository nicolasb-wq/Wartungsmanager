-- 030_technician_message.sql
-- ADR-0052 (Etappe ④b) — Nachrichten zwischen Büro und Techniker, BEIDE Richtungen
-- (Verlauf je Techniker), optional an einen Termin gekoppelt. Mandanten-/RLS-gebunden
-- wie jede Tenant-Tabelle. Erste neue Tabelle der „großen Vision" (④a war reine Sicht).
--
-- Richtung wird NICHT als Spalte geführt, sondern abgeleitet: sender_user_id ==
-- technician_id ⇒ vom Techniker, sonst vom Büro. read_at markiert, wann die
-- Gegenseite den Verlauf gelesen hat (für „ungelesen"-Zähler beidseitig).
CREATE TABLE technician_message (
    id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id  uuid NOT NULL REFERENCES organization(id),
    technician_id    uuid NOT NULL REFERENCES app_user(id),    -- Verlauf DIESES Technikers
    sender_user_id   uuid NOT NULL REFERENCES app_user(id),    -- wer geschrieben hat (Büro ODER Techniker)
    body             text NOT NULL,
    related_task_id  uuid REFERENCES maintenance_task(id),     -- optionaler Bezug (Termin/Kunde)
    created_at       timestamptz NOT NULL DEFAULT now(),
    read_at          timestamptz                               -- von der Gegenseite gelesen
);
ALTER TABLE technician_message OWNER TO wm_migrator;

SELECT enable_rls('technician_message');
-- SELECT/INSERT wie üblich; UPDATE nur für read_at (Lese-Quittung). Kein DELETE —
-- Verlauf bleibt nachvollziehbar (kein Löschen einzelner Nachrichten über die App).
GRANT SELECT, INSERT, UPDATE ON technician_message TO wm_app;

-- Verlauf je Techniker, chronologisch (org-gescopet).
CREATE INDEX ix_techmsg_tech_created
    ON technician_message (organization_id, technician_id, created_at);
