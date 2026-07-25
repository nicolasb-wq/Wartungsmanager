-- 041_invoice_payment.sql
-- Zahlungen (ADR-0071) — Zahlungseingänge je Rechnung, auch als TEILzahlungen. „Bezahlt" wird
-- damit centgenau: bezahlt = Summe der Zahlungen, offen = Rechnungsbetrag + Mahngebühr − bezahlt.
-- Die Rechnung selbst bleibt unverändert; Zahlungen sind ein eigener Beleg-Nebenstrang. Geld in
-- GANZZAHLIGEN CENT. Löschen ist erlaubt (Korrektur von Fehleingaben) und wird auditiert.

CREATE TABLE invoice_payment (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id   uuid NOT NULL REFERENCES organization(id),
    invoice_id        uuid NOT NULL REFERENCES invoice(id) ON DELETE CASCADE,
    amount_cents      int  NOT NULL CHECK (amount_cents > 0),   -- positiver Zahlungseingang
    paid_on           date NOT NULL,                            -- Zahlungsdatum (ohne Uhrzeit)
    note              text,
    created_at        timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE invoice_payment OWNER TO wm_migrator;
SELECT enable_rls('invoice_payment');
GRANT SELECT, INSERT, DELETE ON invoice_payment TO wm_app;
CREATE INDEX ix_invoice_payment_invoice ON invoice_payment (invoice_id, paid_on);
