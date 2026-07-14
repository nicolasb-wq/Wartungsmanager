-- 016_fk_indexes.sql
-- Code-Review-Befund (Performance): Fremdschlüssel-Spalten, nach denen die
-- Adapter filtern/joinen, hatten keinen Index. Postgres legt für FKs KEINEN
-- Index automatisch an — Folge: Sequential Scans bei jedem Lookup (z. B.
-- „Objekte eines Kunden", „Entwurf zu einer Aufgabe") UND langsame FK-Prüfungen
-- beim Löschen der Elternzeile. Die Indizes sind (organization_id, fk), weil RLS
-- jeder Query implizit organization_id = current_org voranstellt — so greift der
-- Index für den Mandanten-Scope UND den Fremdschlüssel.
CREATE INDEX IF NOT EXISTS ix_property_org_customer ON property (organization_id, customer_id);
CREATE INDEX IF NOT EXISTS ix_room_org_property     ON room (organization_id, property_id);
CREATE INDEX IF NOT EXISTS ix_plan_org_asset        ON maintenance_plan (organization_id, asset_id);
CREATE INDEX IF NOT EXISTS ix_task_org_plan         ON maintenance_task (organization_id, plan_id);
CREATE INDEX IF NOT EXISTS ix_protocol_org_task     ON protocol (organization_id, task_id);
CREATE INDEX IF NOT EXISTS ix_defect_org_protocol   ON defect (organization_id, protocol_id);
-- Verkaufschancen-Pipeline filtert/sortiert nach status.
CREATE INDEX IF NOT EXISTS ix_defect_org_status     ON defect (organization_id, status);
