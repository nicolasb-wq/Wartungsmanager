-- 006_checklists.sql
-- AP 7.1: Checklisten-Vorlagen. System-Vorlagen (organization_id IS NULL) sind
-- die "Duplizieren & anpassen"-Basis für eigene Vorlagen der Betriebe.
-- Item-Typen: check (OK/Mangel/n.a.) | measurement (Zahl + Einheit) | note (Freitext)

CREATE TABLE checklist_template (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid REFERENCES organization(id),   -- NULL = System-Vorlage
    name            text NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE checklist_template OWNER TO wm_migrator;

CREATE TABLE checklist_item_template (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    organization_id uuid REFERENCES organization(id),   -- redundant zur Vorlage, für RLS
    template_id     uuid NOT NULL REFERENCES checklist_template(id) ON DELETE CASCADE,
    position        int NOT NULL,
    label           text NOT NULL,
    item_type       text NOT NULL DEFAULT 'check' CHECK (item_type IN ('check','measurement','note')),
    unit            text,                               -- nur bei measurement (z. B. 'bar', '%')
    UNIQUE (template_id, position)
);
ALTER TABLE checklist_item_template OWNER TO wm_migrator;

-- Verknüpfung: Plan → Vorlage (Default kommt aus dem Katalog)
ALTER TABLE asset_category  ADD COLUMN default_checklist_template_id uuid REFERENCES checklist_template(id);
ALTER TABLE maintenance_plan ADD COLUMN checklist_template_id        uuid REFERENCES checklist_template(id);

-- RLS: gleiche Sonderpolicy wie asset_category (System lesbar, eigene schreibbar)
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['checklist_template','checklist_item_template'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('ALTER TABLE %I FORCE ROW LEVEL SECURITY', t);
        EXECUTE format($p$CREATE POLICY tpl_read ON %I FOR SELECT
            USING (organization_id IS NULL
                   OR organization_id = current_setting('app.current_org')::uuid)$p$, t);
        EXECUTE format($p$CREATE POLICY tpl_ins ON %I FOR INSERT
            WITH CHECK (organization_id = current_setting('app.current_org')::uuid)$p$, t);
        EXECUTE format($p$CREATE POLICY tpl_upd ON %I FOR UPDATE
            USING (organization_id = current_setting('app.current_org')::uuid)
            WITH CHECK (organization_id = current_setting('app.current_org')::uuid)$p$, t);
        EXECUTE format($p$CREATE POLICY tpl_del ON %I FOR DELETE
            USING (organization_id = current_setting('app.current_org')::uuid)$p$, t);
    END LOOP;
END $$;
GRANT SELECT, INSERT, UPDATE, DELETE ON checklist_template, checklist_item_template TO wm_app;

-- ---------------------------------------------------------------------------
-- System-Vorlagen (SHK-Praxiswissen). Seed-Funktion hält es lesbar.
-- ---------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION seed_template(
    p_name text, p_category text, p_items jsonb) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE tpl_id uuid; itm jsonb; pos int := 0;
BEGIN
    INSERT INTO checklist_template (organization_id, name) VALUES (NULL, p_name)
        RETURNING id INTO tpl_id;
    FOR itm IN SELECT * FROM jsonb_array_elements(p_items) LOOP
        pos := pos + 10;
        INSERT INTO checklist_item_template (organization_id, template_id, position, label, item_type, unit)
        VALUES (NULL, tpl_id, pos, itm->>'l',
                COALESCE(itm->>'t', 'check'), itm->>'u');
    END LOOP;
    UPDATE asset_category SET default_checklist_template_id = tpl_id
        WHERE organization_id IS NULL AND name = p_category;
END $$;

SELECT seed_template('Wartung Gastherme / Gas-Brennwertgerät', 'Gastherme / Gas-Brennwertgerät', '[
 {"l":"Sichtprüfung Gerät, Abgasweg und Aufstellraum"},
 {"l":"Brenner und Wärmetauscher reinigen"},
 {"l":"Zünd- und Ionisationselektrode prüfen/einstellen"},
 {"l":"Abgasmessung CO2","t":"measurement","u":"%"},
 {"l":"Abgastemperatur","t":"measurement","u":"°C"},
 {"l":"Anlagendruck prüfen/nachfüllen","t":"measurement","u":"bar"},
 {"l":"Vordruck Ausdehnungsgefäß","t":"measurement","u":"bar"},
 {"l":"Gas-Dichtheitsprüfung aller lösbaren Verbindungen"},
 {"l":"Sicherheitsventil auf Funktion prüfen"},
 {"l":"Kondensatablauf und Siphon reinigen"},
 {"l":"Funktionstest Heizbetrieb und Warmwasser"},
 {"l":"Bemerkungen","t":"note"}
]'::jsonb);

SELECT seed_template('Wartung Öl-Brennwertgerät / Ölkessel', 'Ölkessel / Öl-Brennwertgerät', '[
 {"l":"Sichtprüfung Kessel, Ölleitungen und Aufstellraum"},
 {"l":"Brennkammer und Heizflächen reinigen"},
 {"l":"Öldüse tauschen"},
 {"l":"Ölfilter tauschen / Ölabsperrventil prüfen"},
 {"l":"Rußzahl messen","t":"measurement","u":"Rz"},
 {"l":"Abgastemperatur","t":"measurement","u":"°C"},
 {"l":"CO2-Gehalt Abgas","t":"measurement","u":"%"},
 {"l":"Anlagendruck prüfen/nachfüllen","t":"measurement","u":"bar"},
 {"l":"Sicherheitsventil und Ausdehnungsgefäß prüfen"},
 {"l":"Funktionstest Brennerstart und Regelung"},
 {"l":"Bemerkungen","t":"note"}
]'::jsonb);

SELECT seed_template('Wartung Wärmepumpe Luft/Wasser', 'Wärmepumpe Luft/Wasser', '[
 {"l":"Sichtprüfung Außeneinheit (Beschädigung, Laub, Eis)"},
 {"l":"Verdampfer-Lamellen reinigen"},
 {"l":"Kondensatablauf auf freien Ablauf prüfen"},
 {"l":"Kältekreis-Sichtprüfung auf Öl-/Leckagespuren"},
 {"l":"Vor-/Rücklauftemperatur-Differenz","t":"measurement","u":"K"},
 {"l":"Anlagendruck Heizkreis","t":"measurement","u":"bar"},
 {"l":"Magnetitfilter / Schmutzfänger reinigen"},
 {"l":"Elektrische Anschlüsse auf festen Sitz prüfen"},
 {"l":"Funktionstest Heiz- und ggf. Kühlbetrieb"},
 {"l":"Bemerkungen","t":"note"}
]'::jsonb);

SELECT seed_template('Wartung Enthärtungsanlage', 'Enthärtungsanlage', '[
 {"l":"Sichtprüfung Anlage und Solebehälter"},
 {"l":"Salzvorrat prüfen/auffüllen"},
 {"l":"Rohwasserhärte messen","t":"measurement","u":"°dH"},
 {"l":"Weichwasserhärte messen/einstellen","t":"measurement","u":"°dH"},
 {"l":"Manuelle Regeneration auslösen und beobachten"},
 {"l":"Dichtheit aller Anschlüsse prüfen"},
 {"l":"Hygiene: Solebehälter bei Bedarf reinigen"},
 {"l":"Bemerkungen","t":"note"}
]'::jsonb);

SELECT seed_template('Wartung Hebeanlage', 'Hebeanlage', '[
 {"l":"Sichtprüfung Behälter, Deckel, Leitungen"},
 {"l":"Behälter reinigen, Ablagerungen entfernen"},
 {"l":"Schwimmer-/Niveauschalter auf Funktion prüfen"},
 {"l":"Rückflussverhinderer prüfen"},
 {"l":"Pumpe(n) Probelauf, Laufgeräusch beurteilen"},
 {"l":"Stromaufnahme Pumpe","t":"measurement","u":"A"},
 {"l":"Alarmfunktion (Hochwassermeldung) testen"},
 {"l":"Bemerkungen","t":"note"}
]'::jsonb);

SELECT seed_template('Wartung Lüftungsanlage (KWL)', 'Lüftungsanlage (KWL)', '[
 {"l":"Filter Zuluft tauschen"},
 {"l":"Filter Abluft tauschen"},
 {"l":"Wärmetauscher sichtprüfen/reinigen"},
 {"l":"Kondensatablauf prüfen"},
 {"l":"Ventilatoren auf Laufruhe prüfen"},
 {"l":"Ventile/Auslässe reinigen, Einstellung nicht verstellen"},
 {"l":"Funktionstest aller Lüftungsstufen"},
 {"l":"Bemerkungen","t":"note"}
]'::jsonb);

DROP FUNCTION seed_template(text, text, jsonb);
