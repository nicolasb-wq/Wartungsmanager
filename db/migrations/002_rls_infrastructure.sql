-- 002_rls_infrastructure.sql
-- AP 1.2: Zwei DB-Rollen + wiederverwendbarer RLS-Helper.
-- KERNPRINZIP (Defense in Depth):
--   * wm_migrator = Tabellen-Owner, führt Migrationen aus, verbindet sich NIE aus der App
--   * wm_app      = Anwendungs-User, NICHT Owner (Owner umgehen RLS standardmäßig!)
--   * app.current_org wird pro TRANSAKTION mit set_config(..., true) gesetzt
--     (local => klebt wegen Connection-Pooling nicht an wiederverwendeten Verbindungen)

DO $$
BEGIN
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'wm_migrator') THEN
        CREATE ROLE wm_migrator LOGIN PASSWORD 'migrator_dev_pw';
    END IF;
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'wm_app') THEN
        CREATE ROLE wm_app LOGIN PASSWORD 'app_dev_pw';
    END IF;
END $$;

GRANT CONNECT ON DATABASE wartungsmanager TO wm_app, wm_migrator;
GRANT USAGE ON SCHEMA public TO wm_app;
GRANT ALL ON SCHEMA public TO wm_migrator;

-- Bestehende Tabellen (aus 001) dem Migrator übereignen und der App CRUD geben
DO $$
DECLARE t record;
BEGIN
    FOR t IN SELECT tablename FROM pg_tables WHERE schemaname = 'public' LOOP
        EXECUTE format('ALTER TABLE public.%I OWNER TO wm_migrator', t.tablename);
        EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON public.%I TO wm_app', t.tablename);
    END LOOP;
END $$;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO wm_app;

-- Stolperfalle (a) aus AP 1.2: künftige Tabellen des Migrators automatisch für wm_app freigeben
ALTER DEFAULT PRIVILEGES FOR ROLE wm_migrator IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO wm_app;
ALTER DEFAULT PRIVILEGES FOR ROLE wm_migrator IN SCHEMA public
    GRANT USAGE, SELECT ON SEQUENCES TO wm_app;

-- Helper: Standard-RLS für eine Mandanten-Tabelle aktivieren.
-- Wird in JEDER künftigen Migration für neue Tabellen aufgerufen (HOWTO-migrations.md).
CREATE OR REPLACE FUNCTION enable_rls(tbl regclass) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE format('ALTER TABLE %s ENABLE ROW LEVEL SECURITY', tbl);
    -- FORCE: schützt auch, falls doch mal als Owner zugegriffen wird
    EXECUTE format('ALTER TABLE %s FORCE ROW LEVEL SECURITY', tbl);
    EXECUTE format($p$
        CREATE POLICY tenant_isolation ON %s
        USING (organization_id = current_setting('app.current_org')::uuid)
        WITH CHECK (organization_id = current_setting('app.current_org')::uuid)
    $p$, tbl);
END $$;
