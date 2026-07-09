-- 004_maintenance.sql
-- Phase 4: maintenance_plan + maintenance_task + das harte Idempotenz-Netz.
-- Läuft als wm_migrator (bzw. Superuser bei initdb).

CREATE TABLE maintenance_plan (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id     uuid NOT NULL REFERENCES organization(id),
    asset_id            uuid NOT NULL REFERENCES asset(id),
    interval_months     int  NOT NULL CHECK (interval_months BETWEEN 1 AND 120),
    preferred_month     int  CHECK (preferred_month BETWEEN 1 AND 12),
    is_active           boolean NOT NULL DEFAULT true,
    last_completed_on   date,
    created_at          timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE maintenance_plan OWNER TO wm_migrator;

CREATE TABLE maintenance_task (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid NOT NULL REFERENCES organization(id),
    plan_id         uuid NOT NULL REFERENCES maintenance_plan(id),
    status          text NOT NULL DEFAULT 'due' CHECK (status IN
        ('due','scheduled','confirmed','in_progress','completed','postponed','failed','cancelled')),
    due_from        date NOT NULL,   -- Monatserster
    due_until       date NOT NULL,   -- Monatsletzter
    assigned_user_id uuid REFERENCES app_user(id),
    scheduled_start timestamptz,
    scheduled_end   timestamptz,
    created_at      timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE maintenance_task OWNER TO wm_migrator;

-- ⚠️ AP 4.2 Regel 4, das Sicherheitsnetz gegen Race Conditions:
-- Höchstens EINE nicht-stornierte Aufgabe pro Plan und Fälligkeitsmonat.
CREATE UNIQUE INDEX ux_task_plan_duefrom_open
    ON maintenance_task (plan_id, due_from)
    WHERE status <> 'cancelled';

CREATE INDEX ix_task_org_status_due ON maintenance_task (organization_id, status, due_from);

SELECT enable_rls('maintenance_plan');
SELECT enable_rls('maintenance_task');
GRANT SELECT, INSERT, UPDATE, DELETE ON maintenance_plan, maintenance_task TO wm_app;

-- ---------------------------------------------------------------------------
-- AP 3.3: System-Anlagenkatalog (organization_id IS NULL) — SHK-Fachwissen.
-- Intervalle = übliche Herstellerempfehlung/Praxis; je Betrieb überschreibbar.
-- ---------------------------------------------------------------------------
INSERT INTO asset_category (organization_id, name, default_interval_months) VALUES
 (NULL, 'Gastherme / Gas-Brennwertgerät', 12),
 (NULL, 'Ölkessel / Öl-Brennwertgerät', 12),
 (NULL, 'Pelletkessel', 12),
 (NULL, 'Scheitholzkessel', 12),
 (NULL, 'Wärmepumpe Luft/Wasser', 12),
 (NULL, 'Wärmepumpe Sole/Wasser', 12),
 (NULL, 'Solarthermie-Anlage', 24),
 (NULL, 'Klimasplitgerät', 12),
 (NULL, 'Lüftungsanlage (KWL)', 12),
 (NULL, 'Warmwasserspeicher / Boiler', 24),
 (NULL, 'Enthärtungsanlage', 6),
 (NULL, 'Hebeanlage', 6),
 (NULL, 'Druckerhöhungsanlage', 12),
 (NULL, 'Trinkwasser-Filter (rückspülbar)', 6),
 (NULL, 'Feuerstätte / Kaminofen', 12);
