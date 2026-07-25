-- 042_service_contract.sql
-- Wartungsverträge (ADR-0076) — wiederkehrende Wartungs-/Serviceverträge mit Kunden. Ein Vertrag
-- bündelt: Laufzeit (frei in Monaten = Jahre×12+Monate), festen Preis je Abrechnungsintervall
-- (monatlich/quartalsweise/jährlich), optionale automatische Verlängerung + Kündigungsfrist. Aus
-- einem aktiven Vertrag entstehen automatisch die fälligen Rechnungen (Folge-Migrationen bringen
-- Vertragsrabatt, Anlagen-Abdeckung und Preisindexierung). Geld in GANZZAHLIGEN CENT.
--
-- Fluss: Entwurf → Aktiv (fortlaufende Nummer, Start/Ende, erste Abrechnung) → Gekündigt/Ausgelaufen.
-- Die fortlaufende Vertragsnummer wird ERST bei „aktiv" vergeben (wie bei Rechnung/Angebot).

ALTER TABLE organization
    ADD COLUMN next_contract_number int NOT NULL DEFAULT 1 CHECK (next_contract_number >= 1);

CREATE TABLE service_contract (
    id                 uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id    uuid NOT NULL REFERENCES organization(id),
    customer_id        uuid NOT NULL REFERENCES customer(id),
    number             int,                                          -- fortlaufend je Org, erst ab „aktiv"
    status             text NOT NULL DEFAULT 'draft'
                         CHECK (status IN ('draft','active','cancelled','expired')),
    title              text NOT NULL,
    notes              text,
    -- Laufzeit: Monate insgesamt (z. B. 2 Jahre 6 Monate = 30). Ende = Start + Laufzeit.
    term_months        int  NOT NULL CHECK (term_months BETWEEN 1 AND 600),
    start_on           date,                                         -- bei „aktiv" gesetzt
    end_on             date,                                         -- = start_on + term_months
    -- Abrechnung: fester Preis JE Intervall (Cent), Intervall = monatlich/quartal/jährlich.
    price_cents        int  NOT NULL DEFAULT 0 CHECK (price_cents >= 0),
    billing_interval   text NOT NULL DEFAULT 'yearly'
                         CHECK (billing_interval IN ('monthly','quarterly','yearly')),
    tax_rate_percent   int  NOT NULL CHECK (tax_rate_percent BETWEEN 0 AND 100),   -- Schnappschuss
    small_business     boolean NOT NULL DEFAULT false,                              -- Schnappschuss (§19 UStG)
    -- Verlängerung + Kündigung.
    auto_renew         boolean NOT NULL DEFAULT false,
    renew_term_months  int  CHECK (renew_term_months IS NULL OR renew_term_months BETWEEN 1 AND 600),
    notice_period_days int  NOT NULL DEFAULT 90 CHECK (notice_period_days BETWEEN 0 AND 365),
    -- Abrechnungssteuerung.
    next_invoice_on    date,                                         -- nächste automatische Rechnung
    last_invoiced_on   date,
    -- Kündigung.
    cancelled_on       date,
    cancel_note        text,
    created_at         timestamptz NOT NULL DEFAULT now(),
    UNIQUE (organization_id, number)                                 -- NULLs kollidieren nicht (mehrere Entwürfe ok)
);
ALTER TABLE service_contract OWNER TO wm_migrator;
SELECT enable_rls('service_contract');
GRANT SELECT, INSERT, UPDATE ON service_contract TO wm_app;   -- kein DELETE (Belegkette; „gekündigt" ist ein Status)
CREATE INDEX ix_service_contract_org_created ON service_contract (organization_id, created_at DESC);
-- Für den Abrechnungs-Job: schnelle Suche nach fälligen aktiven Verträgen.
CREATE INDEX ix_service_contract_due ON service_contract (organization_id, status, next_invoice_on);
