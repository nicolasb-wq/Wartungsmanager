# ADR-0062: Betriebsangaben (Absender) fürs Angebots-PDF (D1c)

Status: akzeptiert (2026-07-25). Rundet D1/D1b (ADR-0060/0061) ab.
Bezug (Backend): `db/migrations/035_company_profile.sql`, `Wm.Domain/Identity/Organization.cs`,
`Wm.Infrastructure/Auth/CompanyProfileService.cs`, `Wm.Api/Users/CompanyEndpoints.cs`
(`GET/PUT /api/v1/org/company`), `Wm.Domain/Documents/QuoteHtmlDocument.cs` (Absender im
Kopf, Steuer-IDs im Fuß), `Wm.Infrastructure/Pdf/QuotePdfService.cs`.
Bezug (Frontend): `api/types.ts` (`CompanyProfile`/`CompanyProfileApi`), `http/httpApis.ts`,
`mockUsers.ts`, `api/index.ts`, `pages/Einstellungen.tsx` (Abschnitt „Betriebsangaben").

## Kontext
D1b druckte das Angebot als PDF, aber im Kopf stand nur der Betriebsname — die für ein echtes
Angebot nötige **Absenderanschrift** und die **Steuer-Identität** (USt-IdNr./Steuernummer)
fehlten, weil sie nirgends erfasst waren (in ADR-0061 als ehrliche Grenze notiert). D1c schließt
diese Lücke.

## Entscheidung
Ein **Betriebs-Absenderprofil** am `organization`-Datensatz (genau eines je Betrieb):
- Neue optionale Spalten: `company_street`, `company_postal_code`, `company_city`,
  `company_phone`, `company_email`, `vat_id`, `tax_number` (Migration 035).
- **Eigener Endpoint** `GET/PUT /api/v1/org/company` (admin-only), NICHT in die bestehende
  `OrgSettings` (Versand-Einstellungen) gemischt — die Absender-/Steuer-Identität ist ein
  anderes Anliegen als die Verhaltens-Schalter, und ein positionaler Datensatz mit 13 Feldern
  wäre unlesbar geworden. `CompanyProfileService` liest/schreibt RLS-scoped; leere/Whitespace-
  Eingaben werden zu `null` normalisiert.
- **Validierung schlank:** je Feld max. 200 Zeichen; ist eine E-Mail angegeben, muss sie ein
  „@" mit Text drumherum und kein Leerzeichen haben (kein strenges RFC-Parsing).
- **Angebots-PDF** (`QuoteHtmlDocument`): unter dem Betriebsnamen erscheinen — nur wenn gesetzt —
  Straße, „PLZ Ort", „Tel. …" und E-Mail; die Fußzeile trägt „USt-IdNr.: …" / „Steuernr.: …".
  Alles HTML-escaped. Der `QuotePdfService` zieht die Felder aus der Org in das Model.
- **Frontend:** neuer Admin-Abschnitt „Betriebsangaben (Absender)" unter Einstellungen mit den
  sieben Feldern; Real- und Mock-API (der Demo-Mock ist vorbefüllt, damit das PDF in der
  Vorführung gleich einen Absender zeigt).

## Begründung
- **Am organization-Datensatz** statt eigener Tabelle: es ist genau ein Profil je Betrieb,
  RLS-scoped, kein Lebenszyklus — eine Zeilenerweiterung ist das Einfachste, was funktioniert.
- **Getrennter Endpoint** hält `OrgSettings` fokussiert und vermeidet, dass das Ändern von 13
  Feldern über einen einzigen positionalen Record läuft (Lesbarkeit, weniger Bruch bestehender
  Tests/Aufrufer).
- **Alles optional** respektiert den frisch registrierten Betrieb: das PDF zeigt schlicht nur,
  was gepflegt ist.

## Konsequenzen / Grenzen (ehrlich)
- **Kein Logo** weiterhin (Text-Kopf) — separater Folgeschritt, falls gewünscht.
- **Ich bin kein Anwalt.** Das Feld-Set deckt die üblichen Absender-/Pflichtangaben ab, ist aber
  keine Rechtsberatung: welche Angaben ein Angebot/eine Rechnung im konkreten Fall tragen muss
  (und der genaue § 19-Wortlaut), gehört mit dem Steuerberater/Rechtsbeistand abgestimmt.
- **E-Mail-Prüfung bewusst grob** (ein „@"): keine Zustellprüfung, kein RFC-Vollparser.

## Test-Nachweis (real ausgeführt)
- **Unit** (`Wm.Tests/QuoteHtmlTests` +1): Absenderblock — Anschrift/Kontakt im Kopf, Steuer-IDs
  im Fuß, nur gesetzte Felder, HTML-escaped; ohne Absender keine Absenderzeilen/IDs; teilweise
  gesetzt korrekt → **229 Unit-Tests grün, 0 Fehler**.
- **Integration** (`Wm.IntegrationTests/CompanyEndpointsTests`, 4): Default leer → setzen →
  wieder lesen (Whitespace → null getrimmt), ungültige E-Mail 422, fremde Org sieht nichts
  (org-scoped), ohne Auth 401 → **215 Integrationstests grün, 0 Fehler** (inkl. Migration 035 im
  frischen Schema-Lauf).
- **Frontend:** `tsc --noEmit`, `npm run build` grün; 183 Vitest grün (Mock um CompanyProfile
  erweitert).
- **Browser-E2E** (`e2e/angebote-e2e.mjs` erweitert): setzt vor dem Angebot die Absenderangaben
  per API; das PDF rendert damit im Kopf/Fuß und lädt als echtes ~49-KB-PDF (`%PDF-`, gewachsen
  gegenüber ~44 KB ohne Absender) → **grün (10/10 Prüfungen)**.
