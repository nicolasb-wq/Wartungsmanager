-- 001_core_schema.sql
-- Phase 1 / AP 1.1: Kern-Entities. Konventionen: snake_case, uuid-PK, timestamptz/UTC.
-- Läuft als Superuser (initdb) bzw. wm_migrator (spätere Umgebungen).

CREATE EXTENSION IF NOT EXISTS citext;

CREATE TABLE organization (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name            text NOT NULL,
    email           citext,
    trial_ends_on   date,
    plan            text NOT NULL DEFAULT 'trial',
    -- Versand-Sicherheit (Phase 6): Testmodus ist bei neuen Orgs AN
    external_mail_test_mode boolean NOT NULL DEFAULT true,
    created_at      timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE app_user (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid NOT NULL REFERENCES organization(id),
    email           citext NOT NULL,
    display_name    text NOT NULL,
    role            text NOT NULL CHECK (role IN ('admin','office','technician')),
    password_hash   text,           -- verwaltet von ASP.NET Identity
    is_active       boolean NOT NULL DEFAULT true,
    created_at      timestamptz NOT NULL DEFAULT now(),
    UNIQUE (organization_id, email)
);

CREATE TABLE customer (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid NOT NULL REFERENCES organization(id),
    display_name    text NOT NULL,
    email           citext,
    phone           text,
    street          text,
    postal_code     text,
    city            text,
    email_consent_at    timestamptz,   -- Consent mit Zeitstempel (AP 3.1)
    email_consent       boolean NOT NULL DEFAULT false,
    notes           text,
    deleted_at      timestamptz,       -- Soft-Delete; DSGVO-Löschung = Phase 10
    created_at      timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_customer_org_name ON customer (organization_id, display_name);

CREATE TABLE property (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid NOT NULL REFERENCES organization(id),
    customer_id     uuid NOT NULL REFERENCES customer(id),
    label           text NOT NULL,
    street          text,
    postal_code     text,
    city            text,
    access_notes    text,
    lat             double precision,   -- Geocoding kommt später (YAGNI, AP 3.2)
    lon             double precision,
    created_at      timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_property_org_plz ON property (organization_id, postal_code);

CREATE TABLE room (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid NOT NULL REFERENCES organization(id),
    property_id     uuid NOT NULL REFERENCES property(id),
    name            text NOT NULL
);

-- Katalog: organization_id NULL = System-Eintrag (sichtbar für alle, RLS-Sonderpolicy!)
CREATE TABLE asset_category (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id         uuid REFERENCES organization(id),
    name                    text NOT NULL,
    default_interval_months int NOT NULL DEFAULT 12,
    created_at              timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE asset (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id     uuid NOT NULL REFERENCES organization(id),
    property_id         uuid NOT NULL REFERENCES property(id),
    room_id             uuid REFERENCES room(id),
    asset_category_id   uuid REFERENCES asset_category(id),
    label               text NOT NULL,
    manufacturer        text,
    model               text,
    serial_number       text,
    installed_on        date,
    qr_token            uuid NOT NULL DEFAULT gen_random_uuid(),  -- Nutzung: V1.1
    created_at          timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_asset_org_property ON asset (organization_id, property_id);

-- AP 1.4: Audit-Log
CREATE TABLE audit_log (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    organization_id uuid,
    user_id         uuid,
    entity          text NOT NULL,
    entity_id       text NOT NULL,
    action          text NOT NULL CHECK (action IN ('insert','update','delete')),
    diff            jsonb,
    created_at      timestamptz NOT NULL DEFAULT now()
);
