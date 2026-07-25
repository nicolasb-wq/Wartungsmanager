-- 043_service_contract_asset.sql
-- Wartungsverträge (ADR-0076, P7) — Anlagen-Abdeckung. Ein Vertrag kann konkrete Anlagen (Heizung,
-- Therme, …) abdecken: viele-zu-viele zwischen service_contract und asset. Daraus lässt sich zeigen,
-- welche Anlagen eines Kunden noch OHNE Vertrag sind (Abdeckungslücke), und aus einem aktiven Vertrag
-- können die passenden Wartungspläne erzeugt werden.
--
-- Eine Anlage darf in MEHREREN Verträgen stehen (z. B. Nachfolgevertrag) — die Eindeutigkeit gilt nur
-- je (Vertrag, Anlage). Löschen der Verknüpfung ist erlaubt (kein Beleg, nur eine Zuordnung).

CREATE TABLE service_contract_asset (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id     uuid NOT NULL REFERENCES organization(id),
    service_contract_id uuid NOT NULL REFERENCES service_contract(id),
    asset_id            uuid NOT NULL REFERENCES asset(id),
    created_at          timestamptz NOT NULL DEFAULT now(),
    UNIQUE (service_contract_id, asset_id)
);
ALTER TABLE service_contract_asset OWNER TO wm_migrator;
SELECT enable_rls('service_contract_asset');
GRANT SELECT, INSERT, DELETE ON service_contract_asset TO wm_app;   -- Zuordnung, kein Beleg ⇒ DELETE ok
CREATE INDEX ix_service_contract_asset_contract ON service_contract_asset (service_contract_id);
CREATE INDEX ix_service_contract_asset_asset ON service_contract_asset (asset_id);
