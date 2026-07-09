-- Prüft Seed-Integrität + RLS + "Duplizieren & anpassen"-Flow (läuft als wm_app)
\set ON_ERROR_STOP on

BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
DO $$
DECLARE n int; verknüpft int;
BEGIN
    -- C1: System-Vorlagen sichtbar und mit Katalog verknüpft
    SELECT count(*) INTO n FROM checklist_template WHERE organization_id IS NULL;
    IF n < 6 THEN RAISE EXCEPTION 'FAIL C1: nur % System-Vorlagen sichtbar', n; END IF;
    SELECT count(*) INTO verknüpft FROM asset_category
        WHERE organization_id IS NULL AND default_checklist_template_id IS NOT NULL;
    IF verknüpft < 6 THEN RAISE EXCEPTION 'FAIL C1: nur % Katalogtypen verknüpft', verknüpft; END IF;
    RAISE NOTICE 'PASS C1: % System-Vorlagen, % Katalog-Verknüpfungen', n, verknüpft;

    -- C2: Gastherme-Vorlage hat 8–15 Punkte inkl. Messwerten mit Einheit (AP 7.1)
    SELECT count(*) INTO n FROM checklist_item_template i
        JOIN checklist_template t ON t.id = i.template_id
        WHERE t.name LIKE 'Wartung Gastherme%';
    IF n NOT BETWEEN 8 AND 15 THEN RAISE EXCEPTION 'FAIL C2: Gastherme hat % Punkte', n; END IF;
    SELECT count(*) INTO n FROM checklist_item_template i
        JOIN checklist_template t ON t.id = i.template_id
        WHERE t.name LIKE 'Wartung Gastherme%' AND i.item_type = 'measurement' AND i.unit IS NULL;
    IF n <> 0 THEN RAISE EXCEPTION 'FAIL C2: % Messwerte ohne Einheit', n; END IF;
    RAISE NOTICE 'PASS C2: Gastherme-Vorlage vollständig, alle Messwerte mit Einheit';
END $$;

-- C3: Duplizieren & anpassen — Org A kopiert System-Vorlage und ergänzt Punkt
INSERT INTO checklist_template (organization_id, name)
SELECT '11111111-1111-1111-1111-111111111111', name || ' (eigene)'
FROM checklist_template WHERE organization_id IS NULL AND name LIKE 'Wartung Gastherme%';

INSERT INTO checklist_item_template (organization_id, template_id, position, label, item_type, unit)
SELECT '11111111-1111-1111-1111-111111111111', own.id, i.position, i.label, i.item_type, i.unit
FROM checklist_item_template i
JOIN checklist_template sys ON sys.id = i.template_id AND sys.organization_id IS NULL
    AND sys.name LIKE 'Wartung Gastherme%'
CROSS JOIN (SELECT id FROM checklist_template
            WHERE organization_id = '11111111-1111-1111-1111-111111111111') own;

INSERT INTO checklist_item_template (organization_id, template_id, position, label)
SELECT '11111111-1111-1111-1111-111111111111', id, 999, 'Firmenspezifisch: Aufkleber erneuern'
FROM checklist_template WHERE organization_id = '11111111-1111-1111-1111-111111111111';

DO $$
DECLARE n int;
BEGIN
    SELECT count(*) INTO n FROM checklist_item_template i
        JOIN checklist_template t ON t.id = i.template_id
        WHERE t.organization_id = '11111111-1111-1111-1111-111111111111';
    IF n <> 13 THEN RAISE EXCEPTION 'FAIL C3: Kopie hat % statt 13 Punkte', n; END IF;
    RAISE NOTICE 'PASS C3: Duplizieren & anpassen funktioniert (12 kopiert + 1 eigener)';
END $$;
COMMIT;

-- C4: Org B sieht die eigene Vorlage von Org A nicht, System-Vorlagen schon
BEGIN;
SELECT set_config('app.current_org', '22222222-2222-2222-2222-222222222222', true);
DO $$
DECLARE fremd int; sys int;
BEGIN
    SELECT count(*) INTO fremd FROM checklist_template WHERE name LIKE '%(eigene)%';
    IF fremd <> 0 THEN RAISE EXCEPTION 'FAIL C4: fremde Vorlage sichtbar!'; END IF;
    SELECT count(*) INTO sys FROM checklist_template WHERE organization_id IS NULL;
    IF sys < 6 THEN RAISE EXCEPTION 'FAIL C4: System-Vorlagen fehlen'; END IF;
    RAISE NOTICE 'PASS C4: Vorlagen mandantengetrennt, System-Vorlagen geteilt';
END $$;
COMMIT;

\echo '=== CHECKLISTEN-TEST: ALLE TESTS BESTANDEN ==='
