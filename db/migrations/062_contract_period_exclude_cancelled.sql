-- 062 — Korrektur: eine STORNIERTE Vertragsrechnung darf die Wieder-Abrechnung ihrer
-- Abrechnungsperiode nicht dauerhaft blockieren.
--
-- BEFUND: ux_invoice_contract_period (Migration 051) erzwingt „je Vertrag höchstens EINE
-- Rechnung pro Abrechnungsperiode" — ABER ohne Ausnahme für stornierte Belege. Wird eine
-- versehentlich erzeugte Vertragsrechnung storniert (Issued→Cancelled), bleibt ihr Schlüssel
-- (organization_id, source_contract_id, billed_period_start) im Unique-Index und verhindert,
-- dass für DIESELBE Periode je wieder eine korrekte Rechnung gestellt werden kann — eine
-- Sackgasse bei manuellen Korrekturen. Das Angebots-Pendant ux_invoice_source_quote_active
-- (Migration 055) schließt Stornos längst per „AND status <> 'cancelled'" aus; hier wird die
-- gleiche, bewährte Regel nachgezogen.
--
-- FIX: den Teilindex neu anlegen, erweitert um „AND status <> 'cancelled'". Der Idempotenz-Schutz
-- des automatischen Abrechnungslaufs bleibt vollständig erhalten (zwei AKTIVE Rechnungen derselben
-- Periode sind weiterhin physisch unmöglich); nur stornierte Belege geben ihren Periodenschlüssel
-- wieder frei. Der neue Index ist eine echte Teilmenge des alten ⇒ die Neuerstellung kann an
-- Bestandsdaten nicht scheitern.

DROP INDEX IF EXISTS ux_invoice_contract_period;

CREATE UNIQUE INDEX IF NOT EXISTS ux_invoice_contract_period
    ON invoice (organization_id, source_contract_id, billed_period_start)
    WHERE source_contract_id IS NOT NULL AND status <> 'cancelled';
