-- 044_service_contract_discount.sql
-- Wartungsverträge (ADR-0076, P8) — Vertragsrabatt. Ein prozentualer Nachlass auf den Preis JE
-- Intervall (z. B. 10 % Treuerabatt oder Mehr-Anlagen-Rabatt). Der effektive Preis (= Preis − Rabatt)
-- fließt in die automatische Rechnung UND in MRR/ARR. Prozent bewusst als int (0–100), keine
-- Nachkommastellen — deckt die üblichen Rabatte ab und bleibt einfach nachvollziehbar.

ALTER TABLE service_contract
    ADD COLUMN discount_percent int NOT NULL DEFAULT 0 CHECK (discount_percent BETWEEN 0 AND 100);
