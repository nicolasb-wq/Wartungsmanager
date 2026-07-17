-- 018_audit_activity.sql
-- Aktivitäts-/Revisionsprotokoll. Die Tabelle audit_log existiert seit 001 und
-- hat seit 003 die append-only-RLS (INSERT immer, SELECT nur eigene Org, KEIN
-- UPDATE/DELETE-Policy), war aber weder gemappt noch beschrieben. Jetzt als
-- geschäftliches Aktivitätsprotokoll nutzbar gemacht:
--   * action wird zum semantischen Code (z. B. 'org.settings_changed') statt
--     nur insert/update/delete → altes CHECK entfernen.
--   * summary: menschenlesbarer deutscher Text fürs Admin-Protokoll.
--   * Grants BEWUSST nur SELECT + INSERT (kein UPDATE/DELETE) — revisionssicher
--     auch auf Privileg-Ebene, nicht nur über RLS.
ALTER TABLE audit_log DROP CONSTRAINT IF EXISTS audit_log_action_check;
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS summary text NOT NULL DEFAULT '';

-- Neueste zuerst, je Org (id ist monoton = Einfügereihenfolge).
CREATE INDEX IF NOT EXISTS ix_audit_org_id ON audit_log (organization_id, id DESC);

-- Append-only: NUR lesen + anfügen. Migration 002 hat per Massen-Grant-Schleife
-- audit_log (aus 001) versehentlich mit UPDATE+DELETE an wm_app ausgestattet —
-- das hier explizit ENTZIEHEN, damit die App das Protokoll nicht manipulieren
-- kann (revisionssicher auf Privileg-Ebene, nicht nur über RLS).
-- (GENERATED ALWAYS AS IDENTITY erzeugt die id serverseitig — kein Sequenz-Grant nötig.)
GRANT SELECT, INSERT ON audit_log TO wm_app;
REVOKE UPDATE, DELETE ON audit_log FROM wm_app;
