# ADR-0066: Lager / Materialverwaltung (D3a)

Status: akzeptiert (2026-07-25, Nutzerwahl „mit Rechnungs-Verknüpfung" · „Mindestbestand mit
Warnung" · „Einkaufs- + Verkaufspreis"). Die **Rechnungs-Verknüpfung ist der Folgeschritt D3b**;
D3a liefert den Lager-Kern.
Bezug (Backend): `db/migrations/037_inventory.sql`, `Wm.Domain/Inventory/Material.cs`,
`Wm.Infrastructure/Repositories/MaterialRepository.cs`, `Wm.Api/Inventory/MaterialEndpoints.cs`.
Bezug (Frontend): `api/types.ts`, `api/mockMaterials.ts` + `http/httpApis.ts`,
`pages/Lager.tsx`, `pages/LagerDetail.tsx`, `App.tsx` (Nav/Route).

## Kontext
Für einen Handwerksbetrieb gehört zum Auftrag auch das Material. Bisher gab es keine
Bestandsführung. D3a legt die Basis: Artikel mit Bestand, Nachbestell-Warnung und Preisen; die
Übernahme von Material in Rechnungen/Angebote folgt in D3b.

## Entscheidung
Ein **Lager** (office-only) mit Artikeln und Bestandsbewegungen:
- **Artikel** (`material`): Name, Einheit (Stk/m/l …), aktueller **Bestand**, **Mindestbestand**
  (Nachbestell-Schwelle), **Einkaufs- und Verkaufspreis** (netto, Cent). Nicht gelöscht, sondern
  **ausgemustert** (`active=false`) — Bewegungen verweisen dauerhaft auf den Artikel.
- **Bestandsbewegungen** (`material_movement`, **append-only**): `delta` (+Zugang/−Abgang),
  Grund (`purchase`/`consumption`/`correction`), optionale Notiz. Der Bestand (`material.stock`)
  wird beim Buchen in **derselben Transaktion** fortgeschrieben — Historie und aktueller Stand
  bleiben konsistent.
- **Regel:** ein Abgang, der den Bestand unter 0 zöge, wird **abgewiesen** (422) — man kann nicht
  mehr entnehmen als da ist; Korrekturen (Inventur) sind ein eigener Grund.
- **Mindestbestand-Warnung:** Artikel mit `Bestand < Mindestbestand` (nur aktive) werden als
  „nachbestellen" markiert (Liste + Detail).
- **Mengen** als `numeric(12,2)` (Teilmengen wie 2,5 m), **Geld** in ganzzahligen Cent.
- **Bearbeiten** ändert nur die Stammdaten (Name/Einheit/Mindestbestand/Preise/aktiv), **nie den
  Bestand** — der läuft ausschließlich über Bewegungen.

## Begründung
- **Bestand fortgeschrieben + Bewegungen als Historie** ist der pragmatische Mittelweg: die
  Anzeige braucht keinen Summierungslauf, und die append-only Historie bleibt nachvollziehbar.
- **Kein Löschen (ausmustern)** hält die Historie/Referenzen intakt (wie bei Belegen).
- **Abgang nicht unter 0** verhindert unsinnige Negativbestände; echte Korrekturen laufen bewusst
  über den Grund „Korrektur".

## Konsequenzen / Grenzen (ehrlich)
- **Noch keine Rechnungs-Verknüpfung** — Material in ein Angebot/eine Rechnung übernehmen (mit
  automatischem Abgang) ist **D3b**. D3a ist die eigenständige Bestandsführung.
- **Kein Lieferanten-/Bestell-Management, keine Chargen/Seriennummern, kein Mehrlager** —
  bewusst schlank für die Betriebsgröße.
- **Bewertung/Inventurwert** wird (noch) nicht ausgewiesen; die Preise liegen am Artikel, eine
  Auswertung „Lagerwert" wäre ein kleiner Folgeschritt.

## Test-Nachweis (real ausgeführt)
- **Integration** (`Wm.IntegrationTests/MaterialEndpointsTests`, 4; SchemaMapping 27 Entitäten):
  Anlegen (Bestand 0, unter Mindest ⇒ isLow) → Zugang 10 (Bestand 10, nicht mehr low) → Abgang 7
  (Bestand 3, wieder low, Historie 2) → Abgang 5 abgewiesen 422 (Bestand bleibt 3) → Liste zeigt
  isLow; Bearbeiten ändert Stammdaten nicht den Bestand; fremde Org sieht nichts; 401 →
  **231 Integrationstests grün**.
- **Frontend:** `tsc --noEmit`, `npm run build` grün; 183 Vitest grün (Mock ergänzt).
- **Browser-E2E** (`e2e/lager-e2e.mjs`, echtes Chromium): Artikel anlegen (Mindest 5 →
  „nachbestellen") → Zugang 10 buchen → Bestand 10 Stk, Warnung weg; Serverwahrheit Bestand 10 /
  Verkaufspreis 250 Cent / 1 Bewegung → **grün (6/6 Prüfungen)**, in `run-all-e2e.sh`.
