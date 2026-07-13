-- 010_reminder_settings_feed.sql
-- B4-Vorbereitung: Persistenz für drei bislang nur im Domänencode existierende
-- Konzepte — Org-Reminder-Einstellungen (ReminderPlanner.OrgReminderSettings),
-- ICS-Token-Widerruf (FeedUser.TokenVersion) und der globale Kill-Switch
-- (SendGate.globalExternalSendPaused).

-- (1) Org-Einstellungen für externe Erinnerungen. Defaults bewusst:
--     Erinnerungen AN (Kernnutzen), aber external_mail_test_mode (001) ist
--     ebenfalls AN — es geht also nichts an echte Kunden, bis der Betrieb
--     bewusst scharf schaltet.
ALTER TABLE organization
    ADD COLUMN external_reminders_enabled boolean NOT NULL DEFAULT true,
    ADD COLUMN reminder_lead_days int NOT NULL DEFAULT 14
        CHECK (reminder_lead_days BETWEEN 1 AND 90);

-- (2) ICS-Feed-Widerruf: User zählt Version hoch → alle alten URLs ungültig.
ALTER TABLE app_user
    ADD COLUMN ics_token_version int NOT NULL DEFAULT 1;

-- (3) Feed-Lookup-Policy (AP 5.3): Der Kalender-Feed läuft OHNE Login und damit
-- OHNE Tenant-Kontext, muss aber genau EINEN User über alle Orgs hinweg finden
-- dürfen (Port-Vertrag IIcsFeedPort.GetFeedUserAsync). Statt einer
-- BYPASSRLS-Rolle: eine zusätzliche permissive SELECT-Policy, die exakt die
-- Zeile freigibt, deren id im transaktionslokalen GUC app.feed_user steht.
-- NULLIF fängt den ''-Fall ab (GUC war mal gesetzt und ist zurückgerollt) —
-- sonst würde ''::uuid JEDE app_user-Query auf der Connection zerschießen.
-- WICHTIG für Adapter: Policies werden per OR kombiniert, tenant_isolation
-- wirft aber bei fehlendem app.current_org. Der Feed-Adapter setzt deshalb
-- zusätzlich eine Dummy-Org (Null-UUID, matcht nie) — beides transaktionslokal.
CREATE POLICY feed_user_lookup ON app_user FOR SELECT
    USING (id = NULLIF(current_setting('app.feed_user', true), '')::uuid);

-- (4) Systemweite Konfiguration (KEINE Mandantendaten → bewusst ohne RLS).
-- wm_app darf NUR lesen: Der Kill-Switch wird vom Betreiber (Ops, als
-- wm_migrator/psql) umgelegt, nie von der App selbst — sonst könnte ein
-- kompromittierter App-Prozess seinen eigenen Notaus deaktivieren.
CREATE TABLE app_config (
    key         text PRIMARY KEY,
    value       text NOT NULL,
    updated_at  timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE app_config OWNER TO wm_migrator;
-- Default-Privileges aus 002 gewähren wm_app CRUD auf neue Migrator-Tabellen —
-- hier explizit auf SELECT eindampfen:
REVOKE ALL ON app_config FROM wm_app;
GRANT SELECT ON app_config TO wm_app;

INSERT INTO app_config (key, value) VALUES ('external_send_paused', 'false');
