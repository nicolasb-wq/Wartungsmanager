-- 046_service_contract_price_index.sql
-- Wartungsverträge (ADR-0076, P10) — Preisgleitklausel/Indexierung. Ein fester jährlicher Aufschlag auf
-- den Vertragspreis (z. B. +3 % pro Jahr), der bei der automatischen Verlängerung greift: erreicht ein
-- aktiver Vertrag mit Auto-Verlängerung sein Laufzeitende, wird der Preis vor der neuen Laufzeit um
-- diesen Prozentsatz erhöht. Prozent als int (0–100) — deckt die üblichen Gleitklauseln ab und bleibt
-- nachvollziehbar. 0 = keine Anpassung (bisheriges Verhalten).

ALTER TABLE service_contract
    ADD COLUMN price_index_percent int NOT NULL DEFAULT 0 CHECK (price_index_percent BETWEEN 0 AND 100);
