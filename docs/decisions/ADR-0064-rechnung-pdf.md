# ADR-0064: Rechnung als PDF (D2b)

Status: akzeptiert (2026-07-25). Schließt D2 (Rechnungen) ab; baut auf D2a (ADR-0063) und der
PDF-Pipeline (ADR-0006/0061) auf.
Bezug (Backend): `Wm.Domain/Documents/InvoiceHtmlDocument.cs`,
`Wm.Infrastructure/Pdf/InvoicePdfService.cs`, `Wm.Api/Sales/InvoiceEndpoints.cs`
(`GET /api/v1/invoices/{id}/pdf`), `DependencyInjection.cs`.
Bezug (Frontend): `api/types.ts` (`InvoicesApi.downloadPdf`), `http/httpApis.ts`,
`mockInvoices.ts`, `pages/RechnungDetail.tsx` (Knopf „PDF herunterladen").
**Keine Schema-/Migrations-Änderung.**

## Kontext
D2a lieferte die Rechnung am Bildschirm; für den Versand an den Kunden fehlt das druckbare
Dokument. Die Bankverbindung + das Zahlungsziel sind seit D2a am Betrieb gepflegt (Betriebsangaben);
das PDF macht sie sichtbar.

## Entscheidung
Ein Rechnungs-PDF über dieselbe erprobte Pipeline wie Protokoll-/Angebots-PDF (HTML-Vorlage in der
Domäne → headless Chromium über die Node-Brücke):
- **`InvoiceHtmlDocument`** (Domäne, reine String-Erzeugung): Kopf mit Betriebs-Absender,
  Empfänger, **Rechnungsnummer** (oder „(Entwurf)"), **Rechnungsdatum** und **Fälligkeit**;
  Positionstabelle + Summenblock (Netto/MwSt/Brutto, § 19-Hinweis bei Kleinunternehmer);
  **Zahlungshinweis mit Bankverbindung** („Bitte überweisen … bis zum … auf folgendes Konto:
  IBAN/BIC/Bank") bzw. bei bezahlter Rechnung ein Dankestext; Steuer-IDs im Fuß. Alle Nutzertexte
  HTML-escaped, keine externen Ressourcen.
- **Statuskennzeichnung im PDF:** Entwurf trägt ein diagonales Wasserzeichen **ENTWURF**,
  stornierte Rechnungen **STORNIERT** — jederzeit abrufbar, aber unmissverständlich markiert.
- **`InvoicePdfService`** baut das Model aus der DB (Rechnung + Positionen + Kunde + Org inkl.
  Bankverbindung) und rendert über den geteilten Renderer. **Bewusst ohne Cache** (Entwurf
  veränderlich; Statuswechsel ändern die Darstellung) — jeder Abruf rendert frisch, keine neue
  Tabelle nötig.
- **`GET /api/v1/invoices/{id}/pdf`** (office-only). Fremd/unbekannt ⇒ `InvoiceNotFoundException`
  ⇒ 404 (RLS greift zusätzlich).
- Frontend: Knopf „PDF herunterladen" auf der Rechnungs-Detailseite (Blob-Download wie beim Angebot);
  Entwurfs-Hinweis erklärt den ENTWURF-Vermerk.

## Begründung
- **Pipeline wiederverwenden** hält Angriffsfläche/Wartung klein; das Escaping-/SSRF-Modell ist
  erprobt. Die Geld-/Formatierungshelfer sind bewusst im Dokument dupliziert (klein, pur), damit
  das getestete Angebots-Dokument unangetastet bleibt.
- **Kein Cache** ist für veränderliche Belege korrekt und spart eine Tabelle.
- **ENTWURF/STORNIERT-Wasserzeichen** verhindern, dass ein Roh- oder stornierter Beleg als gültige
  Rechnung beim Kunden landet.

## Konsequenzen / Grenzen (ehrlich)
- **Kein Versand** (E-Mail) — das PDF wird heruntergeladen; automatischer Versand ist ein späterer
  Schritt (A2, braucht SMTP).
- **Kein Logo** (Text-Kopf) — optionaler Folgeschritt.
- **Ich bin kein Anwalt.** Ob das PDF alle Pflichtangaben einer Rechnung nach § 14 UStG trägt
  (u. a. Leistungszeitraum, fortlaufende Nummer, Steuersatz/-betrag) und wie eine echte
  Storno-Rechnung/Gutschrift auszusehen hat, gehört mit dem Steuerberater geprüft; „STORNIERT" ist
  hier ein Sicht-Vermerk, keine steuerlich ausgestaltete Stornierung.

## Test-Nachweis (real ausgeführt)
- **Unit** (`Wm.Tests/InvoiceHtmlTests`, 6): ENTWURF/STORNIERT-Stempel, Nr./Datum/Fälligkeit,
  Zahlungshinweis + Bankverbindung, Dankestext bei bezahlt, Escaping, Summen (400 € + 19 % =
  476 €) → **238 Unit-Tests grün**.
- **Integration** (`Wm.IntegrationTests/InvoicePdfEndpointTests`, 3, gegen ECHTES Chromium):
  gestellte Rechnung → PDF 200 + `%PDF` + > 1000 Bytes; unbekannt 404; ohne Auth 401 → **224
  Integrationstests grün**.
- **Frontend:** `tsc --noEmit`, `npm run build` grün; 183 Vitest grün (Mock um `downloadPdf` erweitert).
- **Browser-E2E** (`e2e/rechnung-e2e.mjs` erweitert): nach „Rechnung stellen" lädt der Knopf ein
  echtes ~41-KB-PDF (`%PDF-`) über die API → **grün (8/8 Prüfungen)**.
