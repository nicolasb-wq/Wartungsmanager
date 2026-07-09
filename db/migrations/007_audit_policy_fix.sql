-- 007_audit_policy_fix.sql
-- Review-Befund 4: audit_insert erlaubte WITH CHECK (true) — damit hätte ein
-- App-Bug Audit-Einträge unter FREMDER organization_id fälschen können.
-- Regelkonform als neue Migration (003 bleibt unangetastet, HOWTO-Regel 1).
DROP POLICY audit_insert ON audit_log;
CREATE POLICY audit_insert ON audit_log FOR INSERT
    WITH CHECK (organization_id IS NULL          -- Systemereignisse ohne Org
                OR organization_id = current_setting('app.current_org')::uuid);
