# ADR-0068: Rechtstexte des Betriebs (A3)

Status: akzeptiert (2026-07-25). Neuer Baustein A3 (nach Abschluss der Belegkette, Block D).
Bezug (Backend): `db/migrations/039_legal_texts.sql`, `Wm.Domain/Identity/Organization.cs`
(`LegalImpressum`/`LegalDatenschutz`/`LegalAgb`), `Wm.Infrastructure/Auth/LegalTextsService.cs`,
`Wm.Api/Users/LegalEndpoints.cs`, sowie die Portal-Anzeige über
`Wm.Domain/Maintenance/Application/CustomerRescheduleService.cs` (`RescheduleView`),
`CustomerRescheduleEfAdapter.cs`, `Wm.Api/Reschedule/RescheduleEndpoints.cs`.
Bezug (Frontend): `lib/legalTemplates.ts`, `pages/Einstellungen.tsx` (Abschnitt „Rechtstexte"),
`pages/TerminVerschieben.tsx` (Fuß „Rechtliches"), `api/types.ts`,
`api/http/httpApis.ts`/`api/mockUsers.ts`/`api/mockReschedule.ts`/`api/index.ts`.

## Kontext
Ein Betrieb, der eine Web-Anwendung betreibt (und eine login-lose Kundenseite anbietet), braucht
ein **Impressum** (§ 5 DDG, früher § 5 TMG) und eine **Datenschutzerklärung** (DSGVO); AGB sind
optional nützlich. Bisher gab es dafür keinen Ort in der Anwendung.

## Entscheidung
- **Speicherung am `organization`-Datensatz** (Migration 039: drei nullbare `text`-Spalten
  `legal_impressum`, `legal_datenschutz`, `legal_agb`) — **nicht** als eigene Tabelle. Genau ein
  Satz Rechtstexte je Betrieb, exakt wie die Betriebsangaben (ADR-0062). Kein neues RLS-Aggregat,
  keine Lookup-Policy, kein Schema-Test-Eintrag; die bestehende `tenant_isolation` deckt alles ab.
  **Datenmodell-Änderung vorab angekündigt.**
- **Bearbeiten admin-only** über `GET`/`PUT /api/v1/org/legal` (analog `…/org/company`), mit
  Audit-Eintrag `org.legal_changed`, Trim→null und Längenobergrenze (20 000 Zeichen je Text).
  In den **Einstellungen** ein Abschnitt „Rechtstexte" mit drei Textfeldern.
- **Vorlagen als Frontend-Starthilfe** (`lib/legalTemplates.ts`): „Vorlage einfügen" erzeugt einen
  deutschen Textbaustein und **befüllt bekannte Betriebsangaben** (Firmenname aus dem Konto,
  Anschrift/Kontakt/USt-IdNr. aus den Betriebsangaben); Lücken bleiben als `[Platzhalter]`. Das
  Backend kennt die Vorlagen nicht — es speichert nur den fertigen Text.
- **Öffentliche Anzeige über das bestehende Kunden-Portal** (login-lose Terminseite,
  ADR-0049): Impressum + Datenschutz reisen im bereits im Org-Scope gejointen
  `organization`-Datensatz mit in die `RescheduleView` und erscheinen als aufklappbarer Fuß.
  **Kein** neuer anonymer Endpoint, **kein** öffentlicher Org-Slug, **keine** neue RLS-Policy —
  die Org ist auf diesem Pfad bereits sicher aus dem HMAC-Token abgeleitet. AGB gehören nicht auf
  die Terminseite und werden dort nicht ausgeliefert (das DTO hat kein AGB-Feld).

## Begründung
- **Spalten statt Tabelle**: minimaler, konsistenter Eingriff; die Belegkette hat gezeigt, dass ein
  Satz je Org am `organization`-Datensatz gut trägt.
- **Portal-Kopplung statt eigener öffentlicher Seite**: die Terminseite ist der EINZIGE anonyme
  Kundenkontaktpunkt heute und der Ort, an dem Impressum/Datenschutz rechtlich hingehören. Ein
  eigenständiger öffentlicher `/impressum/<slug>`-Pfad hätte Org-Slugs, eine anonyme Lese-Policy
  auf `organization` und eine neue Route erfordert — mehr Fläche und Risiko ohne heutigen Mehrwert.

## Konsequenzen / Grenzen (ehrlich)
- **Ich bin kein Anwalt/Steuerberater.** Die Vorlagen sind eine Starthilfe, **keine
  Rechtsberatung** — sie müssen vor Veröffentlichung fachlich geprüft und an den Betrieb angepasst
  werden. Das ist in der UI deutlich vermerkt.
- **Sichtbarkeit nur auf der Terminseite:** außerhalb der login-losen Terminseite gibt es (noch)
  keine öffentliche Rechtstexte-Seite. Für Aushänge/Website-Einbindung kopiert der Betrieb den Text.
- **Kein Versionsverlauf** der Texte (nur der Audit-Eintrag „geändert"); die jeweils aktuelle
  Fassung wird gespeichert.

## Test-Nachweis (real ausgeführt)
- **Integration** (`Wm.IntegrationTests/LegalEndpointsTests`, 4): leer→setzen→lesen (AGB nur
  Whitespace ⇒ null); fremde Org sieht nichts; ohne Auth 401; **Durchstich**: gepflegtes Impressum
  + Datenschutz erscheinen auf der login-losen Terminseite (`/reschedule/{token}`), AGB nicht →
  **236 Integrationstests grün** (vorher 232).
- **Unit**: 238 Wm.Tests unverändert grün (RescheduleView um zwei optionale Felder erweitert).
- **Frontend**: `tsc -b` + `npm run build` grün; **187 Vitest** (+4 `legalTemplates`: Vorbelegung
  aus Betriebsangaben, Platzhalter bei Lücken, DSGVO-/BGB-Bezüge).
- **Browser-E2E** (`e2e/rechtstexte-e2e.mjs`, echtes Chromium): Admin setzt Betriebsangaben →
  Einstellungen → „Vorlage einfügen" übernimmt Firmenname + Anschrift → Speichern; Serverwahrheit
  `GET /org/legal` enthält „§ 5 DDG" und „20095 Hamburg", AGB null → in `run-all-e2e.sh`.
