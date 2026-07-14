-- 014_protocol_pdf.sql
-- C2 (AP 8, ADR-0006): PDF-Ablage des abgeschlossenen Protokolls. Eigene Tabelle
-- (NICHT Spalte an protocol) — der Freeze-Trigger (008/009) blockt jedes UPDATE
-- an einem abgeschlossenen Protokoll, ein pdf_bytes an protocol ließe sich nach
-- Abschluss nie befüllen. Lazy: wird beim ersten PDF-Abruf geschrieben.
CREATE TABLE protocol_pdf (
    protocol_id     uuid PRIMARY KEY REFERENCES protocol(id) ON DELETE CASCADE,
    organization_id uuid NOT NULL REFERENCES organization(id),
    pdf_bytes       bytea NOT NULL,
    content_hash    text NOT NULL,          -- Hash des Protokolls beim Rendern (Nachweis)
    created_at      timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE protocol_pdf OWNER TO wm_migrator;

SELECT enable_rls('protocol_pdf');
GRANT SELECT, INSERT, UPDATE, DELETE ON protocol_pdf TO wm_app;
