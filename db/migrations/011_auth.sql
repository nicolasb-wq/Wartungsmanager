-- 011_auth.sql
-- B5: Auth-Persistenz. Drei Bausteine:
--  (1) global eindeutige Login-E-Mail (Produktentscheidung V1: ein User = eine
--      Org; Login per E-Mail wäre sonst mehrdeutig — ADR-0007).
--  (2) Login-Lookup-Policy: /auth/login läuft OHNE Tenant-Kontext und muss
--      genau EINEN User über alle Orgs finden — gleiches bewährtes Muster wie
--      feed_user_lookup (010): transaktionslokales GUC + permissive Policy.
--  (3) refresh_token: Rotations-Journal. Es wird NIE der Token gespeichert,
--      nur sein SHA-256-Hash — ein DB-Leak gibt keinem Angreifer Sitzungen.

-- (1) app_user.email ist citext (case-insensitiv) — der globale Index macht
-- die E-Mail mandantenübergreifend eindeutig. UNIQUE(org,email) aus 001 bleibt
-- (harmlos, engere Regel gewinnt).
CREATE UNIQUE INDEX ux_app_user_email_global ON app_user (email);

-- (2) Login-Lookup (Muster aus 010, inkl. NULLIF-Härtung gegen ''-Reste):
CREATE POLICY login_email_lookup ON app_user FOR SELECT
    USING (email = NULLIF(current_setting('app.login_email', true), '')::citext);

-- (3) Rotations-Journal. RLS wie jede Mandanten-Tabelle; zusätzlich eine
-- Lookup-Policy für /auth/refresh (läuft vor jeder Authentifizierung):
-- sichtbar wird ausschließlich die Zeile, deren token_hash im GUC steht.
CREATE TABLE refresh_token (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid NOT NULL REFERENCES organization(id),
    user_id         uuid NOT NULL REFERENCES app_user(id),
    token_hash      text NOT NULL UNIQUE,
    expires_at      timestamptz NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    revoked_at      timestamptz
);
ALTER TABLE refresh_token OWNER TO wm_migrator;
CREATE INDEX ix_refresh_token_user ON refresh_token (user_id, revoked_at);

SELECT enable_rls('refresh_token');
GRANT SELECT, INSERT, UPDATE, DELETE ON refresh_token TO wm_app;

CREATE POLICY refresh_token_lookup ON refresh_token FOR SELECT
    USING (token_hash = NULLIF(current_setting('app.refresh_lookup', true), ''));
