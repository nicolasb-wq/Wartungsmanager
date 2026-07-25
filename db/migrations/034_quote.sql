-- 034_quote.sql
-- D1 (ADR-0060) — Angebote aus Mängeln. Der Mangel-Zustandsautomat kennt „quoted"
-- bereits (Protocol.cs / DefectStateMachine): ein Angebot hebt gewählte offene Mängel
-- auf „angeboten" und macht je Mangel eine Position.
--
-- Geld in GANZZAHLIGEN CENT (kein Float ⇒ kein Rundungsfehler). MwSt-Satz +
-- Kleinunternehmer werden als SCHNAPPSCHUSS auf das Angebot geschrieben: ändert der
-- Betrieb später seine Einstellung, bleiben alte Angebote unverändert.

-- Angebots-Zähler (fortlaufend je Org) + MwSt-Einstellungen am Betrieb.
ALTER TABLE organization
    ADD COLUMN next_quote_number int NOT NULL DEFAULT 1 CHECK (next_quote_number >= 1),
    ADD COLUMN quote_tax_rate_percent int NOT NULL DEFAULT 19 CHECK (quote_tax_rate_percent BETWEEN 0 AND 100),
    ADD COLUMN small_business boolean NOT NULL DEFAULT false;

CREATE TABLE quote (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id   uuid NOT NULL REFERENCES organization(id),
    customer_id       uuid NOT NULL REFERENCES customer(id),
    number            int NOT NULL,                                   -- fortlaufend je Org
    status            text NOT NULL DEFAULT 'draft'
                        CHECK (status IN ('draft','sent','accepted','rejected')),
    tax_rate_percent  int NOT NULL CHECK (tax_rate_percent BETWEEN 0 AND 100),   -- Schnappschuss
    small_business    boolean NOT NULL DEFAULT false,                            -- Schnappschuss (§19 UStG)
    title             text,
    notes             text,
    created_at        timestamptz NOT NULL DEFAULT now(),
    UNIQUE (organization_id, number)
);
ALTER TABLE quote OWNER TO wm_migrator;
SELECT enable_rls('quote');
-- Kein DELETE (Belegkette bleibt nachvollziehbar); „verworfen" ist ein Status.
GRANT SELECT, INSERT, UPDATE ON quote TO wm_app;
CREATE INDEX ix_quote_org_created ON quote (organization_id, created_at DESC);

CREATE TABLE quote_line (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id   uuid NOT NULL REFERENCES organization(id),
    quote_id          uuid NOT NULL REFERENCES quote(id) ON DELETE CASCADE,
    position          int NOT NULL,                                   -- Reihenfolge
    description       text NOT NULL,
    quantity          numeric(10,2) NOT NULL DEFAULT 1 CHECK (quantity > 0),
    unit_price_cents  int NOT NULL DEFAULT 0 CHECK (unit_price_cents >= 0),   -- Einzelpreis NETTO
    source_defect_id  uuid REFERENCES defect(id),                     -- woraus erzeugt (optional)
    created_at        timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE quote_line OWNER TO wm_migrator;
SELECT enable_rls('quote_line');
-- Positionen sind im Entwurf editier-/löschbar (anders als der Beleg selbst).
GRANT SELECT, INSERT, UPDATE, DELETE ON quote_line TO wm_app;
CREATE INDEX ix_quote_line_quote ON quote_line (quote_id, position);
