# ADR-0063: Rechnungen aus Angeboten (D2a)

Status: akzeptiert (2026-07-25, Nutzerwahl „aus Angebot ODER frei" · „vollständige Zahlungsangaben
(Zahlungsziel/Fälligkeit, offen/bezahlt, Bankverbindung)" · „Entwurf → Gestellt → Bezahlt (+
Storniert)"). Bildschirm-Rechnung; das **Rechnungs-PDF ist der Folgeschritt D2b**.
Bezug (Backend): `db/migrations/036_invoice.sql`, `Wm.Domain/Sales/Invoice.cs`,
`Wm.Infrastructure/Repositories/InvoiceRepository.cs`, `Wm.Api/Sales/InvoiceEndpoints.cs`,
`Wm.Domain/Identity/Organization.cs`, `CompanyProfileService`/`CompanyEndpoints` (+ Bank/
Zahlungsziel). Bezug (Frontend): `api/types.ts`, `api/mockInvoices.ts` + `http/httpApis.ts`,
`pages/Rechnungen.tsx`, `pages/RechnungDetail.tsx`, `pages/AngebotDetail.tsx` (Knopf „Rechnung
erstellen"), `pages/Einstellungen.tsx` (Bank + Zahlungsziel). Eröffnet die Belegkette Rechnung.

## Kontext
Nach Angebot (D1) fehlte der Abschluss: die Rechnung. Ein angenommenes Angebot trägt bereits
Positionen, Kunde und MwSt-Schnappschuss; daraus soll per Knopf eine Rechnung entstehen — plus
freie Rechnungen ohne vorheriges Angebot.

## Entscheidung
Ein neues Aggregat **Rechnung** (Büro-only):
- **Entstehung** (Nutzerwahl): aus einem **angenommenen** Angebot (Positionen/MwSt als
  Schnappschuss übernommen, `source_quote_id` verweist zurück) ODER **frei** für einen Kunden
  (MwSt-Schnappschuss aus der aktuellen Org-Vorgabe). Ein Angebot wird **nur einmal** abgerechnet
  (nicht-stornierte Rechnung ⇒ 422).
- **Fortlaufende Nummer ERST bei „Gestellt"** (rechtliche Praxis: nur echte Rechnungen bekommen
  eine lückenlose Nummer). Der Entwurf hat `number = NULL`; beim Übergang Entwurf→Gestellt werden
  Nummer (`organization.next_invoice_number`), **Rechnungsdatum** und **Fälligkeit**
  (= Rechnungsdatum + Zahlungsziel) gesetzt. „Bezahlt" setzt das **Zahldatum**.
- **Status** (Nutzerwahl): `Entwurf → Gestellt → Bezahlt`, `Storniert` aus Entwurf oder Gestellt
  (`InvoiceStateMachine`). Positionen sind **nur im Entwurf** editierbar; eine Rechnung **ohne
  Positionen kann nicht gestellt** werden (422).
- **Zahlungsangaben** (Nutzerwahl „vollständig"): Zahlungsziel je Rechnung als Schnappschuss
  aus `organization.default_payment_term_days`; **Bankverbindung** (IBAN/BIC/Bank) + Zahlungsziel
  am Betrieb pflegbar (in die „Betriebsangaben" integriert). Sie erscheinen im Rechnungs-PDF (D2b).
- Geld in Cent; Summen über dieselbe **`QuoteMath`** wie das Angebot (eine Rundungsquelle).

## Datenmodell (vorab angekündigt, dann umgesetzt)
- Neue Tabellen `invoice` (Kopf: Kunde, Nummer NULL-bar, Status, Steuer-Schnappschuss,
  `payment_term_days`, `source_quote_id`, `issued_on`/`due_on`/`paid_on`) und `invoice_line`.
  Beide mit RLS/FORCE; `invoice` ohne DELETE-Grant (Belegkette; „storniert" ist ein Status),
  `invoice_line` mit DELETE (Entwurf); `UNIQUE(organization_id, number)` (NULLs kollidieren nicht).
- `organization` += `next_invoice_number`, `default_payment_term_days`, `iban`, `bic`, `bank_name`.

## Begründung
- **Nummer erst bei Gestellt** ist buchhalterisch korrekt (keine Nummern für verworfene Entwürfe,
  lückenlose Folge). `UNIQUE(org, number)` mit NULL-baren Nummern erlaubt beliebig viele Entwürfe.
- **Schnappschuss** (MwSt/Positionen/Zahlungsziel) hält die Rechnung stabil, auch wenn sich Angebot
  oder Org-Vorgaben später ändern.
- **Editierbar nur im Entwurf** schützt gestellte Rechnungen; der Zustandsautomat macht die
  erlaubten Wege explizit.
- **`QuoteMath` wiederverwenden** statt zweiter Geld-Mathematik — eine getestete Rundungsregel.

## Konsequenzen / Grenzen (ehrlich)
- **Noch kein PDF** und kein Versand — Folge D2b (das PDF zeigt dann Bank, Zahlungsziel,
  Fälligkeit). Die Rechnung ist vorerst ein Bildschirm-Beleg.
- **Kein Mahnwesen/keine Teilzahlung** — „bezahlt" ist ein Ganz-oder-nicht-Status; Überfälligkeit
  wird in der Liste nur angezeigt.
- **Ich bin kein Anwalt.** Pflichtangaben einer Rechnung (§ 14 UStG) und der Umgang mit Storno/
  Gutschrift gehören mit dem Steuerberater abgestimmt; „Storniert" ist hier ein einfacher Status,
  keine steuerlich ausgestaltete Storno-Rechnung.
- **Frei-Rechnung** übernimmt den MwSt-Satz der aktuellen Org-Vorgabe (kein Angebotsbezug).

## Test-Nachweis (real ausgeführt)
- **Unit Backend** (`Wm.Tests/InvoiceTests`, 3): InvoiceStateMachine (erlaubte/verbotene Übergänge,
  Endzustände, EnsureTransition) → **232 Unit-Tests grün**.
- **Integration Backend** (`Wm.IntegrationTests/InvoiceEndpointsTests`, 6; SchemaMapping 25
  Entitäten): aus angenommenem Angebot erzeugen→stellen(Nr. 1/Datum/Fälligkeit)→bezahlt(Datum),
  Sprung Entwurf→Bezahlt 422, gestellt nicht editierbar 409, nicht-angenommenes Angebot 422,
  Angebot nur einmal 422, freie Rechnung ohne Positionen nicht stellbar 422, Cross-Org, 401 →
  **221 Integrationstests grün**.
- **Frontend:** `tsc --noEmit`, `npm run build` (streng) grün; 183 Vitest grün (Mock um Rechnungen
  erweitert).
- **Browser-E2E** (`e2e/rechnung-e2e.mjs`, echtes Chromium): angenommenes Angebot → „Rechnung
  erstellen" (Positionen übernommen, brutto 476,00 € = 400 + 19 %) → „Rechnung stellen" (#1,
  Fälligkeit = Rechnungsdatum + 14 Tage) → „Als bezahlt markieren"; Serverwahrheit Status `paid`,
  47600 Cent, alle Datumsangaben gesetzt → **grün (7/7 Prüfungen)**.
