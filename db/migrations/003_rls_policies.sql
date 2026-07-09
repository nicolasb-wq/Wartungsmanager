-- 003_rls_policies.sql
-- AP 1.2 Schritt 2: RLS auf alle Mandanten-Tabellen.

SELECT enable_rls('app_user');
SELECT enable_rls('customer');
SELECT enable_rls('property');
SELECT enable_rls('room');
SELECT enable_rls('asset');

-- Sonderfall organization: Zeile selbst hat keine organization_id-Spalte im
-- klassischen Sinn — die id IST die Org.
ALTER TABLE organization ENABLE ROW LEVEL SECURITY;
ALTER TABLE organization FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON organization
    USING (id = current_setting('app.current_org')::uuid)
    WITH CHECK (id = current_setting('app.current_org')::uuid);

-- Sonderfall Katalog (Stolperfalle (c) aus AP 1.2):
-- System-Einträge (organization_id IS NULL) sind für alle lesbar,
-- eigene Einträge nur für die eigene Org; schreiben nur eigene.
ALTER TABLE asset_category ENABLE ROW LEVEL SECURITY;
ALTER TABLE asset_category FORCE ROW LEVEL SECURITY;
CREATE POLICY catalog_read ON asset_category FOR SELECT
    USING (organization_id IS NULL
           OR organization_id = current_setting('app.current_org')::uuid);
CREATE POLICY catalog_write_ins ON asset_category FOR INSERT
    WITH CHECK (organization_id = current_setting('app.current_org')::uuid);
CREATE POLICY catalog_write_upd ON asset_category FOR UPDATE
    USING (organization_id = current_setting('app.current_org')::uuid)
    WITH CHECK (organization_id = current_setting('app.current_org')::uuid);
CREATE POLICY catalog_write_del ON asset_category FOR DELETE
    USING (organization_id = current_setting('app.current_org')::uuid);

-- Sonderfall audit_log (AP 1.4): Schreiben immer erlaubt (App journalisiert),
-- Lesen nur eigene Org.
ALTER TABLE audit_log ENABLE ROW LEVEL SECURITY;
ALTER TABLE audit_log FORCE ROW LEVEL SECURITY;
CREATE POLICY audit_insert ON audit_log FOR INSERT WITH CHECK (true);
CREATE POLICY audit_read   ON audit_log FOR SELECT
    USING (organization_id = current_setting('app.current_org')::uuid);
