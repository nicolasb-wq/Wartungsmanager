-- 055 — v2-Funde V2-9 und V2-10: fehlende Eindeutigkeits-Netze auf Datenbankebene.
--
-- Beide Stellen sicherten eine „höchstens einmal"-Invariante NUR im Anwendungscode per
-- Check-then-insert (erst prüfen, dann einfügen). Unter READ COMMITTED sehen zwei
-- gleichzeitige Transaktionen die noch nicht committete Zeile der jeweils anderen nicht —
-- beide prüfen „gibt's noch nicht" und legen an. Ein Unique-Index im Schema ist der einzige
-- Rückhalt, der das WIRKLICH verhindert.

-- V2-9: höchstens EIN Wartungsplan je Anlage.
-- `PlanRepository.UpsertAsync`/`GetActiveByAssetAsync` nutzen `SingleOrDefault(p => p.AssetId == …)`,
-- verlassen sich also auf genau eine Zeile je Anlage. Ohne Unique konnten zwei gleichzeitige
-- Upserts (z. B. Vertrags-Auto-Plan-Generierung parallel zur manuellen Planpflege) ZWEI aktive
-- Pläne anlegen. Ab dann wirft jeder weitere SingleOrDefault ⇒ HTTP 500 — dauerhaft, bis die DB
-- von Hand bereinigt wird; zusätzlich doppelte Aufgabengenerierung. `asset_id` ist global
-- eindeutig (PK von asset), daher genügt die eine Spalte.
CREATE UNIQUE INDEX IF NOT EXISTS ux_plan_asset ON maintenance_plan (asset_id);

-- V2-10: ein angenommenes Angebot höchstens EINMAL in eine (nicht stornierte) Rechnung überführen.
-- `InvoiceRepository.CreateAsync` prüft `AnyAsync(SourceQuoteId == qid && Status != Cancelled)` und
-- legt dann an — check-then-insert. Zwei gleichzeitige „Rechnung aus Angebot Q" sehen beide
-- „noch nicht" und erzeugen zwei Entwürfe; beide können gestellt werden ⇒ Kunde zweimal für
-- dasselbe Angebot berechnet. Teilindex, damit stornierte Rechnungen die Neuausstellung nicht
-- blockieren und freie Rechnungen (source_quote_id IS NULL) unberührt bleiben.
CREATE UNIQUE INDEX IF NOT EXISTS ux_invoice_source_quote_active
    ON invoice (organization_id, source_quote_id)
    WHERE source_quote_id IS NOT NULL AND status <> 'cancelled';
