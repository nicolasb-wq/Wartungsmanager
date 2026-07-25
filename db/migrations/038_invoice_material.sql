-- 038_invoice_material.sql
-- D3b (ADR-0067) — Material auf Rechnung. Eine Rechnungsposition kann aus einem
-- Lagerartikel entstehen; beim STELLEN der Rechnung wird je solcher Position ein
-- Lager-Abgang gebucht (das Material ist mit der Abrechnung verbraucht). Entwürfe/
-- Bearbeiten fassen den Bestand NICHT an.

ALTER TABLE invoice_line
    ADD COLUMN source_material_id uuid REFERENCES material(id);
