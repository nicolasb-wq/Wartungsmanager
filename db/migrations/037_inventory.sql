-- 037_inventory.sql
-- D3a (ADR-0066) — Lager/Materialverwaltung. Artikel mit Bestand, Mindestbestand
-- (Nachbestell-Warnung) und Einkaufs-/Verkaufspreis. Bestandsänderungen laufen über
-- Bewegungen (Zugang = Lieferung, Abgang = Entnahme, Korrektur) — append-only Historie;
-- der aktuelle Bestand (material.stock) wird in derselben Transaktion fortgeschrieben.
--
-- Menge/Bestand als numeric(12,2) (Teilmengen wie 2,5 m möglich); Geld in ganzzahligen Cent.

CREATE TABLE material (
    id                   uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id      uuid NOT NULL REFERENCES organization(id),
    name                 text NOT NULL,
    unit                 text NOT NULL DEFAULT 'Stk',          -- Stk, m, l, h, kg …
    stock                numeric(12,2) NOT NULL DEFAULT 0,     -- aktueller Bestand
    min_stock            numeric(12,2) NOT NULL DEFAULT 0 CHECK (min_stock >= 0),  -- Nachbestell-Schwelle
    purchase_price_cents int NOT NULL DEFAULT 0 CHECK (purchase_price_cents >= 0), -- Einkauf netto
    sale_price_cents     int NOT NULL DEFAULT 0 CHECK (sale_price_cents >= 0),     -- Verkauf netto
    active               boolean NOT NULL DEFAULT true,        -- ausgemustert statt gelöscht
    created_at           timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE material OWNER TO wm_migrator;
SELECT enable_rls('material');
-- Kein DELETE (Bewegungen verweisen auf den Artikel); „ausgemustert" ist active=false.
GRANT SELECT, INSERT, UPDATE ON material TO wm_app;
CREATE INDEX ix_material_org ON material (organization_id, active, name);

CREATE TABLE material_movement (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id   uuid NOT NULL REFERENCES organization(id),
    material_id       uuid NOT NULL REFERENCES material(id),
    delta             numeric(12,2) NOT NULL CHECK (delta <> 0),  -- +Zugang / -Abgang
    reason            text NOT NULL CHECK (reason IN ('purchase','consumption','correction')),
    note              text,
    created_at        timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE material_movement OWNER TO wm_migrator;
SELECT enable_rls('material_movement');
-- Append-only: Bewegungen werden nie geändert/gelöscht (nachvollziehbare Historie).
GRANT SELECT, INSERT ON material_movement TO wm_app;
CREATE INDEX ix_material_movement ON material_movement (material_id, created_at DESC);
