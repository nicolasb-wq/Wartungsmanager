# ADR-0067: Material auf Rechnung/Angebot (D3b)

Status: akzeptiert (2026-07-25). Schließt D3 (und damit die Belegkette) ab; baut auf D2 (ADR-0063)
und D3a (ADR-0066) auf.
Bezug (Backend): `db/migrations/038_invoice_material.sql`, `Wm.Domain/Sales/Invoice.cs`
(`InvoiceLine.SourceMaterialId`), `Wm.Infrastructure/Repositories/InvoiceRepository.cs`
(Abgang beim Stellen), `Wm.Api/Sales/InvoiceEndpoints.cs`, `WmModelConfig` (FK).
Bezug (Frontend): `components/MaterialPicker.tsx`, `pages/RechnungDetail.tsx`,
`pages/AngebotDetail.tsx`, `api/types.ts` (sourceMaterialId), `api/mockInvoices.ts`/`mockMaterials.ts`.

## Kontext
D3a führte das Lager ein (Artikel, Bestand, Bewegungen). D3b verbindet es mit der Abrechnung:
Material aus dem Lager in eine Rechnung übernehmen; beim Stellen der Rechnung ist das Material real
verbraucht und soll automatisch aus dem Bestand ausgebucht werden.

## Entscheidung
- **Rechnungsposition merkt sich den Artikel:** `invoice_line.source_material_id` (nullable,
  Migration 038, FK → material). Auf einer **Entwurfs-Rechnung** übernimmt „+ Material aus Lager"
  einen Artikel als Position (Beschreibung = Name, Einzelpreis = **Verkaufspreis**, Menge 1,
  editierbar) mit gesetztem `source_material_id`.
- **Abgang beim STELLEN, nicht beim Hinzufügen:** erst der Übergang Entwurf → Gestellt bucht je
  Material-Position einen **Lager-Abgang** (Bewegung `consumption`, Notiz „Rechnung Nr. N"), in
  DERSELBEN Transaktion wie Nummer/Datum. So fassen **Entwürfe und Bearbeiten den Bestand nie an**
  (Positionen werden beim Speichern komplett ersetzt — ein add-time-Abgang wäre nicht
  rückholbar); ein verworfener Entwurf bewegt nichts.
- **Bewusst OHNE Negativ-Sperre** beim Ausbuchen: das Material wurde am Auftrag real verwendet;
  ist der Zählbestand zu niedrig, geht er ins Minus und wird per **Korrektur** (D3a) bereinigt —
  die Rechnung bildet die Realität ab, nicht der Lagerstand die Rechnung.
- **Angebot:** „+ Material aus Lager" übernimmt dort **nur Beschreibung + Verkaufspreis** (kein
  `source_material_id`, kein Abgang) — ein Angebot verbraucht nichts; der Abgang bucht erst auf der
  Rechnung. Beide Editoren teilen den `MaterialPicker`.

## Begründung
- **Ausbuchen beim Stellen** ist der einzige Zeitpunkt, der zur bestehenden Mechanik passt
  (Entwurfszeilen werden beim Speichern ersetzt) und semantisch korrekt ist (gestellt = verkauft).
- **Kein Rückbuchen nötig:** solange nicht gestellt, ist nichts gebucht; Storno einer gestellten
  Rechnung bucht (noch) nicht zurück — bewusste Grenze (siehe unten).
- **Negativbestand zulassen** priorisiert die Belegwahrheit; der Lagerstand ist ein Hilfswert, den
  eine Korrektur richtigstellt.

## Konsequenzen / Grenzen (ehrlich)
- **Storno bucht nicht zurück:** wird eine gestellte Rechnung storniert, bleibt der Lager-Abgang
  stehen; die Rückbuchung müsste manuell per Korrektur erfolgen. Automatisches Zurückbuchen wäre
  ein Folgeschritt.
- **Kein Reservieren** im Entwurf — der Bestand sinkt erst beim Stellen; zwei gleichzeitige
  Entwürfe „sehen" denselben Bestand.
- **Ich bin kein Anwalt/Steuerberater.** Wie Materialentnahme buchhalterisch/steuerlich zu führen
  ist, bleibt mit dem Steuerberater abzustimmen.

## Test-Nachweis (real ausgeführt)
- **Integration** (`Wm.IntegrationTests/InvoiceMaterialTests`): Artikel (Bestand 20) → freie
  Rechnung mit Material-Position (Menge 3) → Entwurf lässt Bestand bei 20 → Stellen bucht Abgang 3
  (Bestand 17, Bewegung `consumption` „Rechnung Nr. …") → **232 Integrationstests grün**.
- **Frontend:** `tsc --noEmit`, `npm run build` grün; 183 Vitest grün (Mocks um Material-Abgang
  beim Stellen erweitert).
- **Browser-E2E** (`e2e/material-rechnung-e2e.mjs`, echtes Chromium): Artikel (Bestand 10) → freie
  Rechnung → „+ Material aus Lager" übernehmen (brutto 5,95 €) → speichern → Rechnung stellen;
  Serverwahrheit Bestand **9**, Abgang −1 (consumption) gebucht → **grün (3/3 Prüfungen)**, in
  `run-all-e2e.sh`.
