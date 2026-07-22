-- 024 — Offline-Schreiben von Anlagen-Stammdaten (ADR-0023).
-- Assets bekommen zwei Spalten für den offline-tauglichen Schreibpfad:
--   * updated_at — Zeilen-Zeitstempel; im App-Code bei jedem Update gesetzt. Dient
--     als LWW-Tiebreak beim feldweisen Merge und als Löschkonflikt-Basis (der Client
--     merkt sich den Wert, den er zuletzt sah, als `baseUpdatedAt`).
--   * deleted_at — Tombstone (Soft-Delete wie customer). Listen/Reads blenden
--     gelöschte Zeilen aus; die Zeile bleibt für Referenzen (Plan/Protokoll) erhalten.
-- RLS bleibt unverändert: asset ist bereits per enable_rls('asset') (003) mandanten-
-- isoliert; die neuen Spalten sind row-, nicht column-level und damit abgedeckt.
-- Soft-Delete läuft als UPDATE (deleted_at setzen) ⇒ greift auf die vorhandene
-- Update-Policy.

ALTER TABLE asset ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now();
ALTER TABLE asset ADD COLUMN deleted_at timestamptz;

-- Aktive Anlagen je Objekt schnell auflisten (der Normalfall); gelöschte sind selten
-- gefragt. Ersetzt den Alltagszugriff des Index aus 001 für den deleted_at IS NULL-Pfad.
CREATE INDEX ix_asset_active ON asset (organization_id, property_id) WHERE deleted_at IS NULL;
