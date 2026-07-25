# ADR-0060: Angebote aus Mängeln (D1)

Status: akzeptiert (2026-07-25, Nutzerwahl „Menge × Einzelpreis" · „19 % Standard, einstellbar
+ Kleinunternehmer-Schalter" · „erst am Bildschirm, PDF als Folge D1b" · „fortlaufende Nummer
+ Status Entwurf/Gesendet/Angenommen/Abgelehnt").
Bezug (Backend): `db/migrations/034_quote.sql`, `Wm.Domain/Sales/Quote.cs`,
`Wm.Infrastructure/Repositories/QuoteRepository.cs`, `Wm.Api/Sales/QuoteEndpoints.cs`,
`Wm.Domain/Identity/Organization.cs` (+ OrgSettings). Bezug (Frontend): `lib/money.ts`,
`api/mockQuotes.ts` + `http/httpApis.ts`, `pages/Angebote.tsx`, `pages/AngebotDetail.tsx`,
`pages/Verkaufschancen.tsx` (Knopf „Angebot erstellen"), `pages/Einstellungen.tsx`
(Abschnitt „Angebote"). Eröffnet Block D.

## Kontext
Die Seite „Chancen" listet bei Wartungen dokumentierte Mängel, aber der Betrieb konnte daraus
bisher kein Angebot erzeugen — der Schritt vom erkannten Mangel zum bezifferten Angebot fehlte.
Der Mangel trägt bereits Beschreibung, Schweregrad und den Kunden (über die Kette
Mangel → Protokoll → Aufgabe → Plan → Anlage → Objekt → Kunde). Der `DefectStatus` kannte
`Quoted` („angeboten") schon als Zielzustand, hatte aber keinen Auslöser.

## Entscheidung
Ein neues Aggregat **Angebot** (Büro-only), das aus einem oder mehreren offenen Mängeln entsteht:
- **Positionen** je `Menge × Einzelpreis` (Nutzerwahl). Geld immer in **ganzen Cent** (kein
  Float); die Zeilensumme rundet kaufmännisch (`AwayFromZero`). Beim Erstellen wird je Mangel
  eine Position aus der Mangelbeschreibung angelegt (Menge 1, Preis 0 — der Betrieb ergänzt).
- **Kunde aus den Mängeln abgeleitet** (Join-Kette); Angebote quer über mehrere Kunden werden
  mit 422 abgewiesen. Beim Erstellen wechseln die übernommenen Mängel `offen → angeboten`.
- **MwSt** als Org-Vorgabe: `quote_tax_rate_percent` (Standard 19, 0..100 einstellbar) und
  `small_business` (§ 19 UStG ⇒ ohne MwSt). Beide werden beim Erstellen als **Schnappschuss**
  ins Angebot kopiert — spätere Änderungen der Vorgabe wirken nur auf künftige Angebote.
- **Fortlaufende Nummer** je Betrieb aus `organization.next_quote_number`
  (`UNIQUE(organization_id, number)`); **Status** `Entwurf → Gesendet → Angenommen/Abgelehnt`
  (+ Rücksprung nach Entwurf) über eine `QuoteStateMachine` (unerlaubte Sprünge → 409/422).
  Positionen sind **nur im Entwurf** editierbar.
- **Kein PDF in D1** (Nutzerwahl): das Angebot lebt vorerst am Bildschirm; die PDF-Ausgabe ist
  die Folge **D1b**.

Rechenlogik doppelt und deckungsgleich: `Wm.Domain/Sales/QuoteMath` (Backend, Wahrheit für die
gespeicherten Summen) und `frontend/src/lib/money.ts` (Live-Summen im Editor) — beide runden
gleich, beide unit-getestet.

## Begründung
- **Cent-Integer + kaufmännische Rundung** vermeidet die klassischen Float-Centfehler und hält
  Front- und Backend deckungsgleich (dieselbe Rundungsregel, dieselben Testfälle).
- **MwSt als Schnappschuss** ist buchhalterisch korrekt: ein einmal gestelltes Angebot darf sich
  nicht rückwirkend ändern, wenn der Betrieb später den Satz oder den Kleinunternehmer-Schalter
  umstellt.
- **Editierbar nur im Entwurf** schützt gesendete Angebote vor stiller Nachbearbeitung; der
  Zustandsautomat macht die erlaubten Wege explizit (statt „alles überall").
- **Aus dem Mangel heraus** (Knopf auf „Chancen") ist der kürzeste Weg vom Fund zum Angebot und
  hält den `DefectStatus` konsistent (`angeboten`).

## Datenmodell (vorab angekündigt, dann umgesetzt)
- Neue Tabellen `quote` (Kopf: Kunde, Nummer, Status, `tax_rate_percent`+`small_business` als
  Snapshot, Betreff/Notiz) und `quote_line` (Beschreibung, `quantity` decimal(10,2),
  `unit_price_cents` int, optional `source_defect_id`). Beide mit RLS (`enable_rls`), FORCE,
  Tenant-Policy; `quote` ohne DELETE-Grant (Angebote werden nicht gelöscht, nur Status),
  `quote_line` mit DELETE (Entwurf neu setzen).
- `organization` += `next_quote_number` (Default 1), `quote_tax_rate_percent` (19),
  `small_business` (false).

## Konsequenzen / Grenzen (ehrlich)
- **Noch kein PDF** und kein Versand — beides Folge (D1b bzw. später). Das Angebot ist ein
  internes Bildschirm-Dokument.
- **Kein Rabatt/keine Staffel/keine Einheit** je Position — bewusst schlank (Menge × Preis).
- **Ich bin kein Anwalt.** Der Kleinunternehmer-Schalter unterdrückt die MwSt-Zeile; die
  steuerlich korrekte Ausweisung (z. B. Hinweistext nach § 19 UStG) gehört auf das spätere PDF
  und ist mit dem Steuerberater des Betriebs abzustimmen.
- **Positionen-Speichern** ersetzt im Entwurf alle Zeilen (löschen + neu anlegen) statt zeilen-
  weisem Diff — einfach und robust für die Betriebsgröße.

## Test-Nachweis (real ausgeführt)
- **Unit Backend** (`Wm.Tests/QuoteTests`, 5): QuoteMath (Zeilensumme gerundet, Zwischensumme,
  MwSt 19 % / 0 bei Kleinunternehmer / Brutto) und QuoteStateMachine (erlaubte/verbotene
  Übergänge, `EnsureTransition` wirft) → **220 Unit-Tests grün, 0 Fehler**.
- **Integration Backend** (`Wm.IntegrationTests/QuoteEndpointsTests`, + SchemaMapping 23
  Entitäten): Erstellen-aus-Mangel (Mangel → angeboten, Nummer 1, netto 2000 / MwSt 380 /
  brutto 2380 bei 2×1000 @ 19 %), Entwurf→Angenommen-Sprung 422, Gesendet→Bearbeiten 409,
  Mangel nicht offen 422, ohne Kunde 422, Cross-Org-Isolation, 401 → **207 Integrationstests
  grün, 0 Fehler**.
- **Unit Frontend** (`lib/__tests__/money.test.ts`, 4) + Gesamt-Vitest → **183 grün / 12
  skipped**. `tsc --noEmit`, `npm run build` (strenger, prüft Testdateien) grün.
- **Browser-E2E** (`e2e/angebote-e2e.mjs`, echtes Chromium gegen echte API, in
  `run-all-e2e.sh` aufgenommen): Mangel aus abgeschlossener Wartung → „Angebot erstellen" auf
  Chancen → Detailseite (#1) → Einzelpreis 150,00 setzen → Live-Brutto 178,50 € → speichern →
  „Als gesendet markieren"; Serverwahrheit: Angebot #1 Status `sent`, brutto 17850 Cent, Kunde
  aus Mangel abgeleitet, Mangel nicht mehr „offen" → **grün (9/9 Prüfungen)**.
