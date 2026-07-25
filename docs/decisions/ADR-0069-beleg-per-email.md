# ADR-0069: Beleg (Angebot/Rechnung) per E-Mail mit PDF-Anhang (A2)

Status: akzeptiert (2026-07-25). Baut auf B8 (Mail-Technik), D1b/D2b (PDF) und D4 (Testmodus) auf.
Bezug (Backend): `Wm.Infrastructure/Mail/MailTransport.cs` (`OutgoingMail` + Anhang),
`Wm.Infrastructure/Mail/DocumentMailService.cs`, `Wm.Api/Sales/DocumentEmail.cs`,
`Wm.Api/Sales/QuoteEndpoints.cs`/`InvoiceEndpoints.cs` (POST `…/email`), Detail-DTOs +=
`CustomerEmail` (`QuoteRepository`/`InvoiceRepository`).
Bezug (Frontend): `components/SendDocumentDialog.tsx`, `lib/documentEmail.ts`,
`pages/AngebotDetail.tsx`/`RechnungDetail.tsx`, `api/types.ts` (`sendEmail`), http/mocks.

## Kontext
Angebote und Rechnungen gibt es als PDF (D1b/D2b), bisher nur zum Herunterladen. Der Betrieb will
sie direkt aus der Anwendung **per E-Mail an die Kundschaft** schicken. Die Mail-Technik (B8, SMTP/
MailKit + Logging-Fallback) und der **Testmodus** (externe Mails gehen während der Einführung an die
Betriebsadresse) existieren bereits — es fehlte der PDF-**Anhang** und ein Versandpfad für Belege.

## Entscheidung
- **Anhang am Transport nachgerüstet:** `OutgoingMail` bekommt optionale Felder
  `AttachmentBytes`/`AttachmentName`; `SmtpMailTransport` baut damit eine `multipart`-Nachricht
  (BodyBuilder), sonst wie bisher reiner Text. Kein neuer Kanal, keine Änderung an den bestehenden
  Sendern (Erinnerungen/Digest).
- **`DocumentMailService`** (Infrastruktur) orchestriert: Empfänger + Testmodus im Org-Scope
  ermitteln (Beleg → Kunde → Org), PDF über den vorhandenen `QuotePdfService`/`InvoicePdfService`
  rendern, mit Anhang versenden. **Testmodus leitet an die Betriebsadresse um** (mit
  `[TESTMODUS]`-Betreff + Hinweis, wohin es normal ginge) — wie bei den Erinnerungen; so geht
  während der Einführung nichts versehentlich an echte Kunden.
- **Empfänger:** vom Büro angegebene Adresse hat Vorrang, sonst die hinterlegte Kunden-E-Mail;
  fehlt beides ⇒ `422` mit klarer Meldung. Bewusst **keine Einwilligungs-Schranke** (`EmailConsent`)
  wie bei Werbe-/Erinnerungsmails: das Zusenden des eigenen Belegs ist eine gezielte 1:1-Handlung
  zur Vertragserfüllung, kein automatischer Massenversand.
- **Begleit-E-Mail vor dem Senden bearbeitbar** (Nutzerwahl): Betreff + Text werden aus Belegnummer
  und Betriebsname vorbelegt (`lib/documentEmail.ts`) und im Panel editiert.
- **Endpoints** `POST /quotes/{id}/email` und `POST /invoices/{id}/email` (office-only), gemeinsame
  Validierung/Abbildung in `DocumentEmail`; Erfolg schreibt einen Audit-Eintrag
  (`quote.emailed`/`invoice.emailed`). **Keine Datenmodell-Änderung** — der Versand wird über das
  Audit-Protokoll festgehalten (kein Versand-Verlauf als eigene Tabelle). Detail-DTOs führen
  zusätzlich `CustomerEmail`, damit die Oberfläche den Empfänger vorbelegen kann.

## Begründung
- **Anhang am `OutgoingMail`** ist der kleinste Eingriff, der alle Sender erben lässt, ohne die
  Erinnerungs-/Digest-Pfade zu berühren.
- **Wiederverwendung** der PDF-Services und der Testmodus-Logik statt Parallel-Implementierung.
- **Audit statt neuer Tabelle:** „wann an wen gesendet" beantwortet das Aktivitätsprotokoll; ein
  eigener Versand-Verlauf wäre für die Betriebsgröße Overhead.

## Konsequenzen / Grenzen (ehrlich)
- **Zum echten Ausliefern in Produktion braucht der Betrieb SMTP-Zugangsdaten** (`Mail:Host` …).
  Ohne SMTP läuft der Logging-Fallback (nichts geht raus); die Funktion, der Testmodus und der
  Anhang sind unabhängig davon bewiesen.
- **Kein Sende-Protokoll je Beleg** in der Oberfläche (nur Audit-Eintrag); keine Empfangs-/
  Öffnungsbestätigung, kein erneuter Versand-Verlauf.
- **Ich bin kein Anwalt/Steuerberater.** Ob und wie ein Beleg per E-Mail zugestellt werden darf
  (Formvorschriften, Einwilligung im Einzelfall), bleibt mit dem Steuerberater/Rechtsrat abzustimmen.

## Test-Nachweis (real ausgeführt)
- **Integration** (`Wm.IntegrationTests/DocumentEmailTests`, 4): Testmodus leitet ans Betriebspostfach
  um (`[TESTMODUS]`-Betreff, **echt gerendertes %PDF** im Anhang, NICHT an den Kunden); ohne
  Testmodus geht die Rechnung an die Kunden-E-Mail (Empfänger leer ⇒ Kundenadresse); ohne jede
  Adresse ⇒ 422; leerer Betreff ⇒ 422 → **240 Integrationstests grün** (vorher 236).
- **Frontend:** `tsc -b` + `npm run build` grün; **190 Vitest** (+3 `documentEmail`).
- **Browser-E2E** (`e2e/rechnung-email-e2e.mjs`, echtes Chromium): Kunde + Rechnung seeden →
  Rechnung öffnen → „Per E-Mail senden" (Empfänger mit Kunden-E-Mail vorbelegt) → senden;
  Erfolgsmeldung bestätigt die **Testmodus-Umleitung an die Betriebsadresse** → in `run-all-e2e.sh`.
