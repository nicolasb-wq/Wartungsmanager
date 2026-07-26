-- 051_invoice_contract_period.sql
--
-- Prüfbefund P-10 — Doppelte Vertragsabrechnung strukturell unmöglich machen.
--
-- Bisher trug eine aus einem Wartungsvertrag erzeugte Rechnung KEINEN Bezug zum Vertrag und
-- keine Angabe, WELCHE Periode sie abdeckt. Damit gab es nichts, woran die Datenbank eine
-- Doppelabrechnung hätte erkennen können: Zwei gleichzeitige „Jetzt abrechnen" (zwei Browser-Tabs,
-- oder ein Klick während der Nachtjob dieselbe Org bearbeitet) lasen beide denselben Termin,
-- erzeugten beide eine gestellte Rechnung und rückten den Vertrag nur EINE Periode weiter.
-- Ergebnis: der Kunde wird real doppelt belastet, beide Belege sind nummeriert und laufen in
-- Offene Posten, CSV-Export und Mahnlauf ein.
--
-- Eine reine Anwendungssperre (FOR UPDATE) würde nur das Zeitfenster verkleinern. Erst der
-- eindeutige Schlüssel unten macht die Abrechnung IDEMPOTENT: die zweite Rechnung derselben
-- Periode ist auf Datenbankebene nicht speicherbar, unabhängig davon, wie viele Prozesse es
-- gleichzeitig versuchen.
--
-- ADDITIV und rückwärtskompatibel: beide Spalten sind NULL-bar. Bestandsrechnungen (auch aus
-- Verträgen) bleiben unverändert und behalten NULL — der Teilindex greift nur für neue Zeilen
-- mit gesetztem Vertragsbezug. Kein Datenverlust, keine Umschreibung vorhandener Belege.

ALTER TABLE invoice
    ADD COLUMN IF NOT EXISTS source_contract_id  uuid REFERENCES service_contract(id),
    ADD COLUMN IF NOT EXISTS billed_period_start date;

-- Beides gehört zusammen: entweder die Rechnung stammt aus einem Vertrag (dann mit Periode),
-- oder sie tut es nicht. Halbe Angaben wären für die Eindeutigkeit wertlos.
ALTER TABLE invoice
    DROP CONSTRAINT IF EXISTS ck_invoice_contract_period;
ALTER TABLE invoice
    ADD CONSTRAINT ck_invoice_contract_period CHECK (
        (source_contract_id IS NULL AND billed_period_start IS NULL)
        OR (source_contract_id IS NOT NULL AND billed_period_start IS NOT NULL));

-- Der eigentliche Schutz: je Vertrag höchstens EINE Rechnung pro Abrechnungsperiode.
-- Teilindex, damit freie Rechnungen (ohne Vertragsbezug) unberührt bleiben.
CREATE UNIQUE INDEX IF NOT EXISTS ux_invoice_contract_period
    ON invoice (organization_id, source_contract_id, billed_period_start)
    WHERE source_contract_id IS NOT NULL;

-- Fremdschlüssel-Index (die Elternprüfung beim Löschen eines Vertrags soll nicht seq-scannen).
CREATE INDEX IF NOT EXISTS ix_invoice_source_contract
    ON invoice (source_contract_id) WHERE source_contract_id IS NOT NULL;

ALTER TABLE invoice OWNER TO wm_migrator;
