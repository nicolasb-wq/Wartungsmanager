-- 058 — Rollen Etappe B: „Kunde" als datenbegrenzter Zugang.
--
-- WARUM: Ein Nutzer mit Rolle 'kunde' (Migration 057) darf ausschließlich die Daten SEINES
-- eigenen Kunden-Datensatzes sehen. Dafür braucht der Login eine Verknüpfung zu genau einem
-- customer. Die Begrenzung selbst erzwingt der schmale Portal-Pfad in der App
-- (/api/v1/portal/*, jede Query filtert auf diese customer_id) — hier nur die Verankerung im
-- Datenmodell.
--
-- INVARIANTE: Nur die Rolle 'kunde' trägt einen Kundenbezug, und sie MUSS einen tragen.
-- Der CHECK bindet beide Richtungen: kunde ⇒ customer_id gesetzt; nicht-kunde ⇒ NULL.
-- Bestehende Zeilen (alle nicht-kunde, customer_id NULL) erfüllen ihn unverändert.

ALTER TABLE app_user
    ADD COLUMN customer_id uuid REFERENCES customer(id);

ALTER TABLE app_user
    ADD CONSTRAINT app_user_customer_role_check
    CHECK ((role = 'kunde') = (customer_id IS NOT NULL));

-- Ein Kunden-Datensatz kann höchstens einen Portal-Login haben (1 Login = 1 Kunde, v1).
CREATE UNIQUE INDEX app_user_customer_id_uq ON app_user (customer_id)
    WHERE customer_id IS NOT NULL;
