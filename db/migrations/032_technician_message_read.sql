-- 032_technician_message_read.sql
-- C1 (ADR-0056) — pro-Nutzer-Lesestand für die Büro↔Techniker-Verläufe (④b, ADR-0052).
--
-- Problem der bisherigen globalen `read_at`-Markierung auf technician_message: sind
-- MEHRERE Büro-Nutzer im selben Verlauf, quittiert der Erste alles als gelesen — die
-- anderen bekommen nie ihren eigenen „neu"-Hinweis. Lösung: ein „bis hierher gelesen"-
-- Zeitstempel JE (Verlauf, Leser). Ungelesen für einen Leser = Nachrichten des Verlaufs,
-- die NICHT von ihm stammen und NACH seinem Lesestand liegen. So hat jeder seinen eigenen
-- Zähler. Ein Verlauf ist der eines Technikers (technician_id).
CREATE TABLE technician_message_read (
    organization_id  uuid NOT NULL REFERENCES organization(id),
    technician_id    uuid NOT NULL REFERENCES app_user(id),   -- welcher Verlauf
    user_id          uuid NOT NULL REFERENCES app_user(id),   -- welcher Leser
    last_read_at     timestamptz NOT NULL,                    -- bis hierher gelesen
    PRIMARY KEY (technician_id, user_id)                      -- app_user-Ids sind global eindeutig
);
ALTER TABLE technician_message_read OWNER TO wm_migrator;

SELECT enable_rls('technician_message_read');
-- Upsert des Lesestands (INSERT … ON CONFLICT DO UPDATE) ⇒ INSERT + UPDATE nötig.
GRANT SELECT, INSERT, UPDATE ON technician_message_read TO wm_app;

-- Der globale read_at wird durch den pro-Nutzer-Lesestand ersetzt und entfällt.
ALTER TABLE technician_message DROP COLUMN read_at;
-- read_at war der EINZIGE UPDATE-Grund auf technician_message ⇒ UPDATE-Recht entziehen
-- (Verlauf ist ab jetzt reines Append; Lesestände liegen in der neuen Tabelle).
REVOKE UPDATE ON technician_message FROM wm_app;
