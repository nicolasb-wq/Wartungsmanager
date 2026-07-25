# ADR-0065: Auswertungen (D4)

Status: akzeptiert (2026-07-25, Nutzerwahl „alle vier Kennzahlen: Umsatz, Offene Posten,
Angebots-Erfolgsquote, Wartungen & Mängel" · „umschaltbares Jahr").
Bezug (Backend): `Wm.Infrastructure/Repositories/ReportsRepository.cs`,
`Wm.Api/Reports/ReportsEndpoints.cs` (`GET /api/v1/reports/yearly?year=`).
Bezug (Frontend): `api/types.ts` (`YearlyReport`/`ReportsApi`), `http/httpApis.ts`,
`api/mockReports.ts`, `pages/Auswertungen.tsx`, `App.tsx` (Nav/Route). **Keine Schema-/
Migrations-Änderung** — reine Aggregation über vorhandene Belege.

## Kontext
Nach Angebot (D1) und Rechnung (D2) liegen die Belege vor, aber es fehlte der geschäftliche
Überblick: Was habe ich eingenommen, wer schuldet noch, wie erfolgreich sind meine Angebote, wie
viel ist zu tun? D4 verdichtet das zu einer Kennzahlensicht.

## Entscheidung
Eine **Auswertungs-Seite** (office-only) mit einer Jahres-Kennzahlensicht (`year` umschaltbar):
- **Ein Read-Endpoint** `GET /reports/yearly?year=` (office-only), der über die vorhandenen
  Tabellen aggregiert — kein Report-Datenmodell, kein Cache, immer live.
- **Kennzahlen** (Nutzerwahl alle vier):
  - **Umsatz** = Summe bezahlter Rechnungen (nach Zahldatum im Jahr) + Monatsaufschlüsselung
    (12 Werte, als Balken).
  - **Offene Posten** = gestellte, unbezahlte Rechnungen — Gesamtsumme + davon überfällig
    (Fälligkeit überschritten). **Aktueller Momentanwert** (jahresunabhängig).
  - **Angebots-Erfolgsquote** = im Jahr erstellte Angebote nach Ausgang (angenommen/abgelehnt/
    offen), Quote = angenommen / (angenommen + abgelehnt); plus **aktuelles offenes Volumen**
    (versendete, unentschiedene Angebote).
  - **Wartungen & Mängel** = abgeschlossene Protokolle im Jahr + aktuell offene Mängel.
- **Geld über `QuoteMath`** (dieselbe Rundung wie Angebot/Rechnung) — die Aggregation lädt die
  Belege mit Positionen und rechnet die Bruttosummen im Dienst.
- **Jahr/Momentanwert getrennt dargestellt:** die Seite gruppiert „Aktuell" (offene Posten,
  offenes Angebotsvolumen, offene Mängel) und „Jahr <n>" (Umsatz, Angebots-Erfolg, erledigte
  Wartungen) mit einem ←/→-Jahresumschalter (Zukunft gesperrt).

## Begründung
- **Kein Report-Datenmodell/Cache:** die Belege sind die Wahrheit; eine Live-Aggregation ist für
  die Betriebsgröße günstig, immer aktuell und spart Migrations-/Konsistenzaufwand.
- **Momentanwert vs. Jahreswert getrennt** ist ehrlich: „offene Posten/Mängel" sind ein Jetzt-
  Stand und würden in einer reinen Jahres-Sicht in die Irre führen — die UI trennt das sichtbar.
- **`QuoteMath` wiederverwenden** hält die Summen deckungsgleich zu den Belegen selbst.

## Konsequenzen / Grenzen (ehrlich)
- **In-Memory-Aggregation:** der Dienst lädt Rechnungen/Angebote mit Positionen und rechnet in C#.
  Für die Betriebsgröße unkritisch; bei sehr vielen Belegen wäre eine SQL-seitige Summierung
  (materialisierte Summen je Beleg) der nächste Schritt.
- **Umsatz = bezahlte Rechnungen** (Ist-Prinzip, nach Zahldatum) — keine Soll-/Ist-Trennung, keine
  Kostenseite/Gewinn. Es ist ein Einnahmen-Überblick, **keine Buchhaltung** („Ich bin kein
  Anwalt/Steuerberater").
- **Demo-Mock** aggregiert aus den Mock-Listen; erledigte Wartungen zählt der Mock nicht mit (→ 0),
  im Real-Modus liefert der Server die echte Zahl.

## Test-Nachweis (real ausgeführt)
- **Integration** (`Wm.IntegrationTests/ReportsEndpointsTests`, 3): gemischter Datensatz (bezahlte
  Rechnung im März, offene + überfällige Rechnung, Angebote angenommen/abgelehnt/versendet,
  abgeschlossenes Protokoll, offener Mangel) → alle Kennzahlen exakt (Umsatz 11900 Cent im März,
  offen 29750/überfällig 5950, 3 Angebote 1/1/1 + Volumen 35700, 1 Wartung, 1 Mangel); fremde Org
  sieht 0; ohne Auth 401 → **227 Integrationstests grün**.
- **Frontend:** `tsc --noEmit`, `npm run build` grün; 183 Vitest grün (Mock ergänzt).
- **Browser-E2E** (`e2e/auswertung-e2e.mjs`, echtes Chromium): bezahlte Rechnung per API →
  Auswertungs-Seite zeigt Jahresumsatz **119,00 €**, Kacheln „Offene Posten"/„Offene Mängel"
  vorhanden, Vorjahr ohne Umsatz (Jahr umschaltbar) → **grün (5/5 Prüfungen)**, in `run-all-e2e.sh`.
