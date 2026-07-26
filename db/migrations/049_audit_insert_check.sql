-- 049_audit_insert_check.sql
-- Review-Fix F13 (Defense-in-Depth): Die Audit-INSERT-Policy war WITH CHECK (true) — theoretisch könnte
-- eine App-Verbindung einen Audit-Eintrag mit FREMDER organization_id schreiben. Die App tut das nie
-- (der SaveChanges-Interceptor erzwingt die aktuelle Org), und Lesen bleibt strikt org-scoped, daher ist
-- das nur eine Append-Integritäts-Kante — hier trotzdem geschlossen: geschrieben werden darf nur mit der
-- eigenen Org. Rein additive Verschärfung, kein Schema-/Spaltenwechsel.

ALTER POLICY audit_insert ON audit_log
    WITH CHECK (organization_id = current_setting('app.current_org')::uuid);
