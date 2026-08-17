-- 067 — CC-1: Konto→Person-Mapping (Venture-OS-Identity, ADR-IDENTITY/A1 ACCEPTED).
--
-- ZWECK: Ein lokales `app_user`-Konto kann KONTROLLIERT auf eine kanonische
-- Venture-OS-Person referenziert werden. Rein additiv — kein Bestandsdatum wird
-- angefasst, kein bestehender Ablauf verändert.
--
-- WAS DIESE TABELLE NICHT IST (A1 §4, DEC-540/590):
--   * KEINE Personendatenbank. Gespeichert wird eine OPAKE Referenz und die
--     Herkunft — KEINE Profildaten (kein Name, keine E-Mail, kein Geburtsdatum).
--     Datensparsamkeit ist hier Architekturvorgabe, nicht Geschmack.
--   * KEINE Berechtigung. Ein Mapping erzeugt weder ROLE noch REL noch Scope noch
--     Policy noch Assignment noch Organisationsmitgliedschaft (DEC-590, RI-2).
--     Nichts im Autorisierungspfad liest diese Tabelle.
--   * KEIN Ersatz für `app_user`. Das Konto bleibt die technische Identität
--     (OBJ-030); es wird NICHT zur Person (OBJ-010) umgedeutet.
--   * KEIN Automatismus. Es wird NIE über Name, E-Mail, Telefon oder Ähnlichkeit
--     gemappt (DEC-590). Unklare Fälle bleiben ungemappt — und ungemappt ist ein
--     GÜLTIGER Zustand, kein Defekt (A1 §5).
--
-- ZWEI-EBENEN-PROVENIENZ (DEC-590, A1 §4) — der Kern des Ganzen:
--   Ebene 2 (UNVERÄNDERLICH): Quellsystem, lokale Kontoreferenz, Beobachtungs-
--            zeitpunkt, damaliger Mapping-/Validierungsstand.
--   Ebene 1 (KORRIGIERBAR):   die kanonische Personauflösung.
--   Eine Korrektur überschreibt NICHTS: sie schließt den alten Stand ab und legt
--   einen NEUEN mit `supersedes_id` an. Damit bleibt „damaliger Wissensstand" von
--   „heutiger Auflösung" unterscheidbar (M-THEN-VALID vs. M-CURRENT, A0) — genau
--   das verlangt DEC-590, und genau deshalb ist die Zeile unten append-only.

CREATE TABLE person_mapping (
    id                   uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    -- Mandantenkontext wie überall im Produkt. Organisation ist Konsistenz-,
    -- Provenienz- und Konfliktprüfungskontext — NICHT Identitätsbestandteil der
    -- Person (WM-IDMAP §21). Identitätsgleichheit erzeugt KEINEN organisations-
    -- übergreifenden Zugriff.
    organization_id      uuid NOT NULL REFERENCES organization(id),

    -- ---- Ebene 2: lokale Herkunft, unveränderlich -------------------------
    -- R3 (DEC-610): ein Mappingdatensatz = GENAU EINE lokale Quellentität.
    source_system        text NOT NULL DEFAULT 'wartungsmanager'
                         CHECK (source_system = 'wartungsmanager'),
    app_user_id          uuid NOT NULL REFERENCES app_user(id),
    -- Beobachtungszeitpunkt: WANN dieser Stand festgestellt wurde. Nicht der
    -- fachliche Beginn — der ist für Altbestand unbekannt und wird nicht erfunden
    -- (WM-IDMAP §19).
    observed_at          timestamptz NOT NULL DEFAULT now(),

    -- ---- Ebene 1: kanonische Personauflösung, korrigierbar ----------------
    -- OPAKE Referenz auf OBJ-010. Absichtlich `text` und ohne Fremdschlüssel: es
    -- gibt im Produkt KEINE Personentabelle, und es darf keine geben (DEC-590).
    canonical_person_ref text NOT NULL CHECK (length(btrim(canonical_person_ref)) > 0),

    -- Fachliche Lebenszyklus-Zustände nach DEC-590 / WM-IDMAP §17. Für die
    -- Projektion zählt ausschliesslich 'active'.
    status               text NOT NULL CHECK (status IN (
                            'proposed','validated','active','disputed','dormant',
                            'superseded','ended','misassigned','merged','split')),
    -- Identitätskonfidenz ist EIGENSCHAFT des Mappings, keine Schwelle im Code
    -- (A1 §4): ein Mapping mit niedriger Konfidenz ist ein Mapping mit Vermerk,
    -- kein automatisch abgelehntes.
    confidence           text NOT NULL DEFAULT 'unspecified'
                         CHECK (confidence IN ('low','medium','high','unspecified')),
    -- Belastbarkeitsart der Zuordnung (WM-IDMAP §16). Bewusst OHNE 'email',
    -- 'phone', 'name' und 'similarity': heuristisches Matching ist verboten, also
    -- kann es hier auch nicht dokumentiert werden.
    evidence_kind        text NOT NULL CHECK (evidence_kind IN (
                            'manual_confirmation','admin_validation',
                            'verified_user_confirmation','import_source')),

    -- ---- Zeitliche Gültigkeit (WM-IDMAP §18) ------------------------------
    valid_from           timestamptz NOT NULL DEFAULT now(),
    valid_to             timestamptz,        -- NULL = laufender Stand
    validated_at         timestamptz,        -- ab wann belastbar aufgelöst

    -- Korrektur-/Ablösebezug: zeigt auf den Stand, den dieser ersetzt. Damit ist
    -- die Korrekturkette lesbar, ohne dass ein alter Stand verändert wurde.
    supersedes_id        uuid REFERENCES person_mapping(id),
    note                 text,

    created_at           timestamptz NOT NULL DEFAULT now(),
    -- WER die Zuordnung vorgenommen hat (Nachvollziehbarkeit, WM-IDMAP §16:
    -- „manuelle Bestätigung ... muss nachvollziehbar sein").
    created_by_user_id   uuid REFERENCES app_user(id),

    -- Ein abgeschlossener Stand braucht einen Endzeitpunkt, ein laufender darf
    -- keinen haben — sonst wäre „aktuell" nicht eindeutig bestimmbar.
    CONSTRAINT ck_person_mapping_open_active CHECK (
        (status = 'active' AND valid_to IS NULL) OR status <> 'active'),
    CONSTRAINT ck_person_mapping_valid_range CHECK (valid_to IS NULL OR valid_to >= valid_from)
);
ALTER TABLE person_mapping OWNER TO wm_migrator;

-- KARDINALITÄT, physisch erzwungen (DEC-540/590, A1 §4):
-- lokales Konto → kanonische Person: HÖCHSTENS EINE AKTIVE.
-- Ohne diesen Index wäre „zwei Personen beanspruchen dasselbe Konto"
-- (WM-IDMAP §23 Fall 7 — ausdrücklich unzulässig) nur eine Codezusicherung; bei
-- zwei gleichzeitigen Anfragen käme sie durch. Vorschläge ('proposed') dürfen
-- dagegen nebeneinander bestehen — das ist der strittige Fall, der geklärt wird.
CREATE UNIQUE INDEX ux_person_mapping_one_active_per_account
    ON person_mapping (app_user_id) WHERE status = 'active';

-- Person → lokale Konten: 0..n. BEWUSST KEIN Unique auf canonical_person_ref —
-- mehrere Konten (auch aus verschiedenen Organisationen) dürfen dieselbe Person
-- referenzieren (WM-IDMAP §15/§21).
CREATE INDEX ix_person_mapping_person   ON person_mapping (organization_id, canonical_person_ref);
CREATE INDEX ix_person_mapping_account  ON person_mapping (organization_id, app_user_id);
CREATE INDEX ix_person_mapping_supersedes ON person_mapping (supersedes_id);

-- Mandantenisolation wie bei jeder Produkttabelle. Cross-Tenant-Auflösung ist
-- damit nicht einmal lesend möglich (WM-IDMAP §21: „Identitätsgleichheit erzeugt
-- keinen organisationsübergreifenden Zugriff").
SELECT enable_rls('person_mapping');
GRANT SELECT, INSERT, UPDATE ON person_mapping TO wm_app;
-- KEIN DELETE für die Anwendung: Mappingstände sind append-only (DEC-590).
-- Der vollständige Rollback des Pakets erfolgt als Migration/DDL, nicht zur Laufzeit.

-- APPEND-ONLY, physisch erzwungen. DEC-590 verlangt: „alte Mappingstände werden
-- nicht überschrieben", „lokale IDs werden nicht überschrieben", „Korrekturen
-- gelten zeitbezogen". Ein UPDATE darf deshalb NUR einen laufenden Stand
-- ABSCHLIESSEN (valid_to setzen, Status auf einen Endzustand, Notiz ergänzen) —
-- niemals die Herkunft (Ebene 2) oder die damalige Auflösung (Ebene 1) verbiegen.
-- Ohne diesen Trigger liesse sich die Historie still umschreiben, und der ganze
-- Nachweiswert des Mappings wäre dahin.
CREATE OR REPLACE FUNCTION person_mapping_append_only() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    -- Ebene 2 + die damalige Auflösung sind unveränderlich.
    IF NEW.source_system      IS DISTINCT FROM OLD.source_system
    OR NEW.app_user_id        IS DISTINCT FROM OLD.app_user_id
    OR NEW.organization_id    IS DISTINCT FROM OLD.organization_id
    OR NEW.observed_at        IS DISTINCT FROM OLD.observed_at
    OR NEW.canonical_person_ref IS DISTINCT FROM OLD.canonical_person_ref
    OR NEW.valid_from         IS DISTINCT FROM OLD.valid_from
    OR NEW.evidence_kind      IS DISTINCT FROM OLD.evidence_kind
    OR NEW.supersedes_id      IS DISTINCT FROM OLD.supersedes_id
    OR NEW.created_at         IS DISTINCT FROM OLD.created_at
    OR NEW.created_by_user_id IS DISTINCT FROM OLD.created_by_user_id THEN
        RAISE EXCEPTION 'Mappingstand ist unveraenderlich (DEC-590 Zwei-Ebenen-Provenienz). '
            'Eine Korrektur schliesst diesen Stand ab und legt einen NEUEN mit supersedes_id an.'
            USING ERRCODE = 'raise_exception';
    END IF;
    -- Ein bereits abgeschlossener Stand bleibt abgeschlossen.
    IF OLD.valid_to IS NOT NULL AND NEW.valid_to IS DISTINCT FROM OLD.valid_to THEN
        RAISE EXCEPTION 'Abgeschlossener Mappingstand kann nicht wieder geoeffnet oder umdatiert werden.'
            USING ERRCODE = 'raise_exception';
    END IF;
    RETURN NEW;
END $$;
ALTER FUNCTION person_mapping_append_only() OWNER TO wm_migrator;

CREATE TRIGGER trg_person_mapping_append_only
    BEFORE UPDATE ON person_mapping
    FOR EACH ROW EXECUTE FUNCTION person_mapping_append_only();

COMMENT ON TABLE person_mapping IS
    'CC-1: Zuordnung lokales app_user-Konto (OBJ-030) zu kanonischer Venture-OS-Person '
    '(OBJ-010). Additiv, append-only, opake Personreferenz ohne Profildaten. Erzeugt KEINE '
    'Berechtigung, KEINE ROLE, KEINE REL. Hoechstens ein aktiver Stand je Konto (R3/DEC-610).';
COMMENT ON COLUMN person_mapping.canonical_person_ref IS
    'Opake Referenz auf OBJ-010. Bewusst ohne Fremdschluessel: im Produkt existiert keine '
    'Personentabelle und darf keine entstehen (DEC-590, keine zweite Personenwahrheit).';
