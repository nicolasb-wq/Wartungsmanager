-- 005_notifications.sql
-- AP 6.1 Schritt 2 + AP 6.2 Schritt 2: Versandjournal + hartes Dedup-Netz.
-- JEDE Mail wird erst als Datensatz 'queued' angelegt, dann versendet —
-- das Journal ist Dedup-Grundlage, Nachweis und Retry-Mechanismus zugleich.

CREATE TABLE notification (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id         uuid NOT NULL REFERENCES organization(id),
    template                text NOT NULL,
    related_task_id         uuid REFERENCES maintenance_task(id),
    recipient_customer_id   uuid REFERENCES customer(id),
    recipient_email         text NOT NULL,
    is_external             boolean NOT NULL DEFAULT false,
    status                  text NOT NULL DEFAULT 'queued' CHECK (status IN
        ('queued','sending','sent','delivered','bounced','failed','blocked')),
    status_detail           text,
    created_at              timestamptz NOT NULL DEFAULT now(),
    sent_at                 timestamptz
);
ALTER TABLE notification OWNER TO wm_migrator;

-- ⚠️ AP 6.2 Nr. 2 — Dedup-Regel hart im Datenmodell:
-- dieselbe externe Erinnerung für dieselbe Aufgabe an denselben Kunden
-- kann physisch nur EINMAL existieren.
CREATE UNIQUE INDEX ux_notification_dedup
    ON notification (template, related_task_id, recipient_customer_id)
    WHERE is_external AND related_task_id IS NOT NULL
                      AND recipient_customer_id IS NOT NULL;

CREATE INDEX ix_notification_org_status ON notification (organization_id, status, created_at);

SELECT enable_rls('notification');
GRANT SELECT, INSERT, UPDATE, DELETE ON notification TO wm_app;
