# ADR-0061: Angebot als PDF (D1b)

Status: akzeptiert (2026-07-25). Baut direkt auf D1 (ADR-0060) auf.
Bezug (Backend): `Wm.Domain/Documents/QuoteHtmlDocument.cs` (reine HTML-Vorlage),
`Wm.Infrastructure/Pdf/QuotePdfService.cs`, `Wm.Api/Sales/QuoteEndpoints.cs`
(`GET /api/v1/quotes/{id}/pdf`), `Wm.Infrastructure/DependencyInjection.cs`.
Bezug (Frontend): `api/types.ts` (`QuotesApi.downloadPdf`), `api/http/httpApis.ts`,
`api/mockQuotes.ts`, `pages/AngebotDetail.tsx` (Knopf „PDF herunterladen").
**Keine Schema-/Migrations-Änderung** — kein neues Datenmodell.

## Kontext
D1 ließ Angebote am Bildschirm entstehen und bewusst ohne PDF (Nutzerwahl „erst am
Bildschirm, PDF als nächster Schritt D1b"). Für den Versand an den Kunden braucht es ein
druckbares Dokument. Die PDF-Pipeline existiert seit C2 (ADR-0006): eine HTML-Vorlage in der
Domäne, gedruckt von headless Chromium über die Node-Brücke `render-pdf.mjs`
(`IProtocolPdfRenderer`).

## Entscheidung
Ein Angebots-PDF, das dieselbe Pipeline wie das Protokoll-PDF nutzt:
- **`QuoteHtmlDocument`** (Domäne, reine String-Erzeugung): Kopf mit Betriebsname, Empfänger
  (Kunde + Adresse), Positionstabelle (Menge × Einzel × Zeilensumme), Summenblock
  (Netto/MwSt/Brutto), Betreff/Notiz. **Alle Nutzertexte werden HTML-escaped** (Schutz vor
  Dokumentfälschung/SSRF, wie beim Protokoll), keine externen Ressourcen, A4 via `@page`.
- **Summen doppelt-deckungsgleich:** das Dokument rechnet die Summen NICHT selbst, sondern über
  dieselben `QuoteMath`-Funktionen wie Backend-Repo und Frontend — eine Rundungsquelle. Geld
  deterministisch deutsch formatiert („1.234,56 €"), ohne CultureInfo.
- **Jederzeit abrufbar, Entwurf mit Vermerk** (Default-Wahl): das PDF ist in jedem Status
  ladbar; solange „Entwurf" trägt es sichtbar ein diagonales Wasserzeichen **ENTWURF**, damit
  ein Rohentwurf nicht als verbindliches Angebot beim Kunden landet. Ab „Gesendet" ohne Vermerk.
- **`QuotePdfService`** baut das Model aus der DB (Angebot + Positionen + Kunde + Org) und rendert
  über den geteilten Renderer. **Bewusst ohne Cache** (anders als das eingefrorene Protokoll):
  ein Angebot im Entwurf ist veränderlich; jeder Abruf rendert frisch — nie stale, keine neue
  Tabelle/Migration. Angebote sind klein, das Rendern ist günstig.
- **`GET /api/v1/quotes/{id}/pdf`** (office-only, wie die übrige Angebots-Gruppe). Fremdes/
  unbekanntes Angebot ⇒ `QuoteNotFoundException` ⇒ 404 (RLS greift zusätzlich).
- Frontend: Knopf „PDF herunterladen" auf der Detailseite lädt den Blob mit Bearer-Header und
  bietet ihn als Datei an (Object-URL, identisch zum Protokoll-PDF).

## Begründung
- **Dieselbe Pipeline wiederverwenden** (statt einer zweiten PDF-Technik) hält die Angriffs-
  fläche und den Wartungsaufwand klein; das Escaping/SSRF-Modell ist bereits erprobt.
- **Kein Cache** ist für veränderliche Entwürfe korrekt und spart eine Tabelle — die Kosten sind
  vernachlässigbar (kleine Dokumente).
- **ENTWURF-Wasserzeichen** verhindert den teuersten Fehlbedienungs-Fall: ein unfertiges Angebot
  wird versehentlich rausgeschickt.

## Konsequenzen / Grenzen (ehrlich)
- **Absenderblock schlank:** das PDF trägt im Kopf den Betriebsnamen und den Empfänger, aber
  (noch) keine vollständige Absenderadresse/USt-IdNr. des Betriebs — die ist bisher nicht
  erfasst (wie schon beim Protokoll-PDF). Ein späterer kleiner Schritt kann Betriebsadresse +
  Steuernummer in den Einstellungen ergänzen und in den Kopf ziehen.
- **Ich bin kein Anwalt.** Der Kleinunternehmer-Fall blendet die MwSt-Zeile aus und druckt den
  Hinweis nach § 19 UStG; die rechtssichere Ausgestaltung (Pflichtangaben eines Angebots,
  Gültigkeitsfristen, AGB) gehört mit dem Steuerberater/Rechtsbeistand des Betriebs abgestimmt.
- **Kein Logo:** der Kopf zeigt den Betriebsnamen als Text (das Logo-Feld der Pipeline wird für
  Angebote nicht befüllt) — ein optionaler Folgeschritt.

## Test-Nachweis (real ausgeführt)
- **Unit** (`Wm.Tests/QuoteHtmlTests`, 8): `FormatEuro` (Tausenderpunkt/Dezimalkomma/negativ),
  `GermanQuantity`, ENTWURF nur im Entwurf, MwSt-Zeile vs. § 19-Hinweis, Summen (150,00 € +
  19 % = 178,50 €), Escaping von Markup in der Positionsbeschreibung, SSRF-Härtung (kein Skript/
  keine externen Referenzen), Betreff/Notiz nur wenn gesetzt → **228 Unit-Tests grün, 0 Fehler**.
- **Integration** (`Wm.IntegrationTests/QuotePdfEndpointTests`, 4, gegen ECHTES Chromium):
  Angebot → PDF 200 + `%PDF`-Magic + > 1000 Bytes; unbekanntes Angebot 404; fremde Org 404 (RLS);
  ohne Auth 401 → **211 Integrationstests grün, 0 Fehler**.
- **Frontend:** `tsc --noEmit`, `npm run build` (streng) grün; 183 Vitest grün (Mock um
  `downloadPdf` erweitert).
- **Browser-E2E** (`e2e/angebote-e2e.mjs` erweitert): nach dem Erstellen lädt der „PDF
  herunterladen"-Knopf ein echtes, von Chromium gerendertes PDF (44 KB, `%PDF-`) über die API →
  **grün (10/10 Prüfungen)**.
