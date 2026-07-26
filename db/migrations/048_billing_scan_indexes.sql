-- 048_billing_scan_indexes.sql
-- Review-Fix F11 + Reminder-Query-Härtung (Phase 3): zwei Indizes für häufige Scans, die bisher
-- gefilterte Table-Scans waren und mit dem Belegvolumen je Org wachsen. Nur additive Indizes —
-- kein Spalten-/Schemawechsel.

-- Offene-Posten- und Mahn-Scans ("status = issued AND due_on < heute") — partiell auf gestellte
-- Rechnungen, damit der Index klein bleibt (Entwürfe/Storno/Bezahlt zählen nicht).
CREATE INDEX ix_invoice_org_status_due
    ON invoice (organization_id, due_on)
    WHERE status = 'issued';

-- Ablauf-/Kündigungs-Erinnerung (P9): "status = active AND end_on <= heute+365" je Org.
CREATE INDEX ix_service_contract_expiry
    ON service_contract (organization_id, status, end_on);
