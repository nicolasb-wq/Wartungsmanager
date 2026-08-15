-- 060 — Perf + Integrität: FK-Indizes auf customer_id + Versandjournal append-only.
--
-- (1) FK-Index-Lücke (Perf): invoice/quote/service_contract haben (organization_id, created_at),
--     aber KEINEN Index auf customer_id. „Alle Belege eines Kunden" (Kundenakte) ist eine
--     Kern-Büroabfrage und lief bisher als org-weiter Sequential Scan; ebenso GDPR-Pfade
--     (Kündigung aktiver Verträge eines Kunden). Konvention wie 016_fk_indexes: (organization_id,
--     fk), weil RLS jeder Query implizit organization_id = current_org voranstellt — der Index
--     greift damit für Mandanten-Scope UND Fremdschlüssel. 016 hatte die Kern-Kette (property,
--     room, plan, task, protocol, defect) abgedeckt, die Beleg-Tabellen aber ausgelassen.
CREATE INDEX IF NOT EXISTS ix_invoice_org_customer          ON invoice (organization_id, customer_id);
CREATE INDEX IF NOT EXISTS ix_quote_org_customer            ON quote (organization_id, customer_id);
CREATE INDEX IF NOT EXISTS ix_service_contract_org_customer ON service_contract (organization_id, customer_id);

-- (2) Versandjournal append-only für wm_app (Integrität): 005 nennt notification den Nachweis,
--     das Retry-Journal UND die Dedup-Basis — trotzdem durfte wm_app Zeilen LÖSCHEN und damit
--     Versand-Nachweise tilgen bzw. den Dedup-Schutz (ux_notification_dedup) durch Löschen+Neu-
--     Anlegen aushebeln. Analog zum bereits gehärteten audit_log (018). Retry läuft über
--     UPDATE status; DELETE wird im gesamten Code nirgends benötigt.
REVOKE DELETE ON notification FROM wm_app;
