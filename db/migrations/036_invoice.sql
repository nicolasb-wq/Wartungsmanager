-- 036_invoice.sql
-- D2a (ADR-0063) — Rechnungen. Entstehen aus einem ANGENOMMENEN Angebot (Positionen/
-- MwSt als Schnappschuss übernommen) ODER frei für einen Kunden. Fluss:
-- Entwurf → Gestellt (fortlaufende Nummer, Rechnungsdatum, Fälligkeit) → Bezahlt (Datum);
-- Storniert für Fehlausstellungen. Geld in GANZZAHLIGEN CENT (kein Float).
--
-- Die fortlaufende, lückenlose Rechnungsnummer wird ERST bei „gestellt" vergeben
-- (rechtliche Praxis: nur echte Rechnungen bekommen eine Nummer) — der Entwurf hat
-- noch keine (number NULL).

-- Rechnungs-Zähler, Standard-Zahlungsziel und Bankverbindung am Betrieb.
ALTER TABLE organization
    ADD COLUMN next_invoice_number    int NOT NULL DEFAULT 1 CHECK (next_invoice_number >= 1),
    ADD COLUMN default_payment_term_days int NOT NULL DEFAULT 14 CHECK (default_payment_term_days BETWEEN 0 AND 365),
    ADD COLUMN iban        text,
    ADD COLUMN bic         text,
    ADD COLUMN bank_name   text;

CREATE TABLE invoice (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id   uuid NOT NULL REFERENCES organization(id),
    customer_id       uuid NOT NULL REFERENCES customer(id),
    number            int,                                            -- fortlaufend je Org, erst bei „gestellt"
    status            text NOT NULL DEFAULT 'draft'
                        CHECK (status IN ('draft','issued','paid','cancelled')),
    tax_rate_percent  int NOT NULL CHECK (tax_rate_percent BETWEEN 0 AND 100),   -- Schnappschuss
    small_business    boolean NOT NULL DEFAULT false,                            -- Schnappschuss (§19 UStG)
    payment_term_days int NOT NULL DEFAULT 14 CHECK (payment_term_days BETWEEN 0 AND 365),  -- Schnappschuss
    title             text,
    notes             text,
    source_quote_id   uuid REFERENCES quote(id),                      -- woraus erzeugt (optional)
    issued_on         date,                                           -- Rechnungsdatum (bei „gestellt")
    due_on            date,                                           -- Fälligkeit = issued_on + Zahlungsziel
    paid_on           date,                                           -- bei „bezahlt"
    created_at        timestamptz NOT NULL DEFAULT now(),
    UNIQUE (organization_id, number)                                  -- NULLs kollidieren nicht (mehrere Entwürfe ok)
);
ALTER TABLE invoice OWNER TO wm_migrator;
SELECT enable_rls('invoice');
-- Kein DELETE (Belegkette lückenlos); „storniert" ist ein Status.
GRANT SELECT, INSERT, UPDATE ON invoice TO wm_app;
CREATE INDEX ix_invoice_org_created ON invoice (organization_id, created_at DESC);

CREATE TABLE invoice_line (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id   uuid NOT NULL REFERENCES organization(id),
    invoice_id        uuid NOT NULL REFERENCES invoice(id) ON DELETE CASCADE,
    position          int NOT NULL,                                   -- Reihenfolge
    description       text NOT NULL,
    quantity          numeric(10,2) NOT NULL DEFAULT 1 CHECK (quantity > 0),
    unit_price_cents  int NOT NULL DEFAULT 0 CHECK (unit_price_cents >= 0),   -- Einzelpreis NETTO
    created_at        timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE invoice_line OWNER TO wm_migrator;
SELECT enable_rls('invoice_line');
-- Positionen sind im Entwurf editier-/löschbar (anders als der Beleg selbst).
GRANT SELECT, INSERT, UPDATE, DELETE ON invoice_line TO wm_app;
CREATE INDEX ix_invoice_line_invoice ON invoice_line (invoice_id, position);
