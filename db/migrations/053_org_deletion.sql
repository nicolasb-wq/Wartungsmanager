-- 053 — Z-25: Konto- und Betriebslöschung durch den Betreiber selbst (Variante A).
--
-- WARUM: Apple (App Store Review Guideline 5.1.1(v), seit 30.06.2022) und Google
-- (User Data policy, durchgesetzt ab 15.04.2024) verlangen beide: Wer Kontoerstellung
-- in der App anbietet, muss die Löschung IN DER APP anbieten. Deaktivieren oder Sperren
-- genügt ausdrücklich nicht. Ohne das wird die App bei beiden Stores abgelehnt.
--
-- WARUM NICHT „alles löschen": Rechnungen unterliegen der Aufbewahrungspflicht (GoBD,
-- §147 AO — üblicherweise 10 Jahre), und die Freeze-Trigger sperren gestellte Rechnungen
-- bewusst gegen Änderung. Google erlaubt genau dafür eine Ausnahme, WENN sie offengelegt
-- wird. Deshalb derselbe Weg, den das Projekt für Kundendaten schon geht (Migration 026):
-- ANONYMISIEREN statt löschen — Personenbezug weg, Belegstruktur bleibt.
--
-- ABLAUF: Antrag → 30 Tage Widerrufsfrist → Anonymisierung durch den Nachtjob.
-- Die Frist schützt vor dem Fehlklick und vor einem übernommenen Konto (wer sich Zugang
-- verschafft, kann den Betrieb nicht in derselben Minute unwiederbringlich zerstören).

ALTER TABLE organization
    ADD COLUMN IF NOT EXISTS deletion_requested_at timestamptz,
    ADD COLUMN IF NOT EXISTS deletion_requested_by uuid REFERENCES app_user(id),
    ADD COLUMN IF NOT EXISTS deletion_effective_on date,
    ADD COLUMN IF NOT EXISTS deleted_at timestamptz;

COMMENT ON COLUMN organization.deletion_requested_at IS
    'Z-25: Zeitpunkt des Löschantrags. NULL = kein Antrag offen.';
COMMENT ON COLUMN organization.deletion_effective_on IS
    'Z-25: Ab diesem Tag führt der Nachtjob die Anonymisierung aus (Antrag + 30 Tage).';
COMMENT ON COLUMN organization.deleted_at IS
    'Z-25: Zeitpunkt der ausgeführten Anonymisierung. Gesetzt = der Betrieb ist erledigt.';

-- Der Nachtjob sucht fällige Anträge über ALLE Betriebe (Migrator-Verbindung, wie der
-- OrgEnumerator). Ein Teilindex hält das billig und bleibt winzig, weil im Normalbetrieb
-- kein einziger Antrag offen ist.
CREATE INDEX IF NOT EXISTS ix_organization_deletion_due
    ON organization (deletion_effective_on)
    WHERE deletion_effective_on IS NOT NULL AND deleted_at IS NULL;

-- ---------------------------------------------------------------------------------
-- anonymize_organization — führt den Löschantrag aus.
--
-- SECURITY DEFINER wie anonymize_customer: nur INNERHALB dieser Funktion ist der
-- Freeze-Bypass offen (anonymizing_bypass() prüft app.anonymizing UND current_user =
-- wm_migrator). Die App-Rolle wm_app kann den Freeze also weiterhin nicht brechen.
--
-- WICHTIG: Alle Tabellen tragen FORCE ROW LEVEL SECURITY — auch der Eigentümer
-- unterliegt der Mandantentrennung. Diese Funktion kann deshalb NUR den Betrieb
-- anfassen, dessen Scope (app.current_org) beim Aufruf gesetzt ist. Der Parameter ist
-- eine zusätzliche, ausdrückliche Prüfung, keine Ersatz-Absicherung.
-- ---------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION anonymize_organization(p_org_id uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
DECLARE
    kunde uuid;
BEGIN
    -- Im Scope sichtbar? Sonst: unbekannt oder fremder Betrieb (RLS) ⇒ nichts tun.
    IF NOT EXISTS (SELECT 1 FROM organization WHERE id = p_org_id AND deleted_at IS NULL) THEN
        RETURN false;
    END IF;

    -- 1. Kundendaten: über die bestehende, erprobte Funktion — ein Weg statt zwei.
    --    Sie räumt Protokolle, Fotos, PDFs, Objekte und den Kunden selbst ab.
    FOR kunde IN SELECT id FROM customer LOOP
        PERFORM anonymize_customer(kunde);
    END LOOP;

    PERFORM set_config('app.anonymizing', 'on', true);   -- LOCAL: nur diese Transaktion

    -- 2. Nutzer des Betriebs: Anmeldung unmöglich machen, Personenbezug entfernen.
    --    Der Passwort-Hash wird durch einen Wert ersetzt, gegen den keine Eingabe je
    --    verifiziert (kein gültiges Hash-Format) — sicherer als ein zufälliges Passwort,
    --    das theoretisch erraten werden könnte.
    DELETE FROM refresh_token WHERE user_id IN (SELECT id FROM app_user);
    UPDATE app_user SET
        email = 'geloescht+' || id::text || '@invalid.local',
        display_name = 'Gelöschter Nutzer',
        password_hash = 'GELOESCHT',
        is_active = false;

    -- 3. Der Betrieb selbst: Name, Kontakt, Bank- und Steuerdaten sind Personenbezug
    --    bzw. Geschäftsgeheimnis und haben nach der Löschung nichts mehr zu suchen.
    --    Rechnungsnummern-Zähler und Zahlenwerte bleiben — sie sind Teil der Belegkette.
    UPDATE organization SET
        name = 'Gelöschter Betrieb',
        email = NULL, company_street = NULL, company_postal_code = NULL,
        company_city = NULL, company_phone = NULL, company_email = NULL,
        vat_id = NULL, tax_number = NULL, iban = NULL, bic = NULL, bank_name = NULL,
        legal_impressum = NULL, legal_datenschutz = NULL, legal_agb = NULL,
        external_reminders_enabled = false,   -- keine Mails mehr aus einem toten Betrieb
        deleted_at = now()
        WHERE id = p_org_id;

    PERFORM set_config('app.anonymizing', 'off', true);   -- Bypass-Fenster sofort schließen
    RETURN true;
END $$;

ALTER FUNCTION anonymize_organization(uuid) OWNER TO wm_migrator;
-- Die App darf die Löschung ANSTOSSEN (Endpoint admin-gated, mit Frist); den
-- Freeze-Bypass trägt allein die DEFINER-Funktion, nicht die App-Rolle.
GRANT EXECUTE ON FUNCTION anonymize_organization(uuid) TO wm_app;
