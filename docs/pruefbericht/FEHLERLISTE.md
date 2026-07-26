# FEHLERLISTE — Tiefenprüfung 2026-07-26

Sortiert nach Schwere. Konfidenz-Marker nach den vereinbarten Standards:
**Bestätigt** = durch Test/Repro belegt · **Glaube ich** = Code gelesen, noch nicht ausgeführt ·
**Unsicher** = Indiz, Gegenprüfung nötig · **Weiß ich nicht** = offen.

Branch: `pruefung/tiefenpruefung-2026-07-26` · Ausgangsstand: Tag `pruefung-ausgangszustand-2026-07-26` (`330db18`)

> **Arbeitsstand:** Diese Datei wird während der Prüfung fortgeschrieben.
> Endgültiger Stand nach Etappe 6.

---

## Legende Schwere

| Stufe | Bedeutung |
|---|---|
| **A — Kritisch** | Datenverlust, Mandantenbruch, Geldfehler, Aussperrung |
| **B — Hoch** | Falsche Fachlogik mit Geschäftsauswirkung, Rechte-/Datenschutzproblem |
| **C — Mittel** | Fehlverhalten im Randfall, Betriebsrisiko |
| **D — Niedrig** | Kosmetik am Verhalten, Inkonsistenz ohne direkte Auswirkung |

---

## B — Hoch

### P-05 · Es gibt KEINEN Passwort-Reset — und kein „Passwort vergessen"
- **Stelle:** `backend/src/Wm.Api/Auth/AuthEndpoints.cs` (nur `register`, `login`, `refresh`, `logout`);
  `frontend/src/api/types.ts:207` (`setPassword` deklariert), `frontend/src/api/http/httpApis.ts:159`
  (implementiert), **kein Aufrufer in der UI**.
- **Befund (Bestätigt, per Code-Lesung + Suche belegt):**
  1. Der Backend-Endpunkt `POST /api/v1/users/{id}/password` (admin-only) existiert und funktioniert.
  2. Das Frontend hat die passende API-Methode `usersApi.setPassword(...)` — sie wird **nirgends
     aufgerufen** (Suche nach `Api.setPassword|users.setPassword|usersApi.setPassword`: 0 Treffer;
     die Treffer in `Anmelden.tsx`/`Einstellungen.tsx` sind React-`useState`-Setter).
  3. Das einzige Passwortfeld der Oberfläche sitzt in `BenutzerAnlegen` (`Einstellungen.tsx:785`) —
     also nur beim **Anlegen**.
  4. Einen „Passwort vergessen"-Fluss gibt es überhaupt nicht (Suche nach
     `forgot|passwordreset|reset-password|recovery` im Backend: 0 Treffer).
- **Auswirkung (Betrieb):**
  - Vergisst ein Techniker sein Passwort, kann der Admin es **über die Oberfläche nicht
    zurücksetzen** — obwohl der Server es könnte. Behelf nur per direktem API-Aufruf.
  - Vergisst der **einzige Admin** sein Passwort, ist der Betrieb **dauerhaft ausgesperrt**. Es gibt
    keinen Selbstbedienungsweg zurück; Rettung nur per Datenbankeingriff.
  - Für einen Pilotbetrieb mit echten Kunden ist das ein Blocker, kein Schönheitsfehler.
- **Korrektur (geplant, klein):** In der Benutzerverwaltung je Zeile „Passwort setzen" ergänzen, das
  den vorhandenen Endpunkt aufruft. Damit ist Punkt 1 gelöst.
  **Zurückgestellt (bewusst):** ein echter „Passwort vergessen"-Fluss per E-Mail-Token ist ein
  eigenes Feature (Token-Tabelle, Ablauf, Mailvorlage, Missbrauchsschutz) — das ist eine
  Richtungsentscheidung und gehört in die Ausbauliste, nicht in eine Prüfungs-Korrektur.
- **Status:** offen

### P-02 · Voll-Export aller Kundendaten ist für JEDE eingeloggte Rolle offen
- **Stelle:** `backend/src/Wm.Api/Crm/CsvEndpoints.cs:18` (Gruppe Zeile 15 setzt nur `RequireAuthorization()`)
- **Befund (Bestätigt, per Code-Lesung belegt):** `GET /api/v1/customers/export.csv` trägt **keine**
  `office`-Policy. Der zugehörige **Import** (Zeile 64) verlangt dagegen ausdrücklich
  `RequireAuthorization("office")`. Die Grenze ist also inkonsistent gezogen.
- **Was rausgeht:** `AllForExportAsync` (CustomerRepository.cs:52) liefert **alle** nicht
  gelöschten Kunden **ohne Paging**; die CSV-Spalten sind
  `Name, E-Mail, Telefon, Straße, PLZ, Ort, E-Mail-Einwilligung, Notizen`
  (`CustomerCsvExport.cs:63-73`) — also der vollständige Kundenstamm inkl. Kontaktdaten und Notizen.
- **Auswirkung:** Ein Techniker-Konto kann den kompletten Kundenstamm mit einem einzigen Aufruf
  abziehen. Das ist kein Mandantenbruch (RLS greift, es bleibt die eigene Org), aber ein
  Rechte-/Datenschutzproblem: Massen-Abfluss in einem Klick ist qualitativ etwas anderes als
  das seitenweise Durchblättern der Kundenliste, und es widerspricht der Datenminimierung.
- **Korrektur (geplant):** `.RequireAuthorization("office")` auf den Export setzen — analog zum
  Import. Integrationstest: Techniker ⇒ 403, Büro ⇒ 200.
- **Status:** offen

---

## C — Mittel

### P-01 · Termine werden nach UTC-Kalendertag einsortiert, „heute" ist aber Berliner Zeit
- **Stelle:**
  - `backend/src/Wm.Domain/Messaging/WeeklyDigest.cs:46-47`
  - `backend/src/Wm.Domain/Maintenance/TechnicianWorkload.cs:43, 51, 67`
  - `backend/src/Wm.Infrastructure/Adapters/CustomerRescheduleEfAdapter.cs:110`
- **Befund (BESTÄTIGT — Beweis-Test ausgeführt, siehe Testausgabe unten):** Seit Review-Phase 2 ist
  „heute" das **Berliner** Kalenderdatum (`WmTime.Today()`, durchgereicht als `clock.Today` bzw.
  `today`, belegt in `MessagingEfAdapters.cs:15` und `TechnicianOverviewRepository.cs:60`).
  Der Termin-Zeitpunkt wird an den genannten Stellen aber mit
  `DateOnly.FromDateTime(x.UtcDateTime)` auf den **UTC**-Kalendertag abgebildet. Es werden also
  zwei verschiedene Tagesbegriffe miteinander verglichen.
- **Rechnung von Hand:** Termin am 15.07.2026 um **00:30 Berliner Zeit** (Sommerzeit, UTC+02:00)
  ist in UTC der **14.07.2026 22:30**. Gegen ein Berliner „heute" = 15.07. gilt
  `UTC-Tag (14.07.) < heute (15.07.)` ⇒ der Termin wird als **vergangen** eingestuft, obwohl er
  heute stattfindet.
- **Fehlerfenster:** lokal **00:00–01:59** (Sommerzeit) bzw. **00:00–00:59** (Winterzeit). Außerhalb
  dieses Fensters stimmen beide Maßstäbe überein.
- **Auswirkung:** Ein früh-morgendlicher Termin (Notdienst) rutscht in der Techniker-Übersicht in
  „kürzlich vergangen" statt „kommend" und fehlt in `Next7Count`; im Wochen-Digest wird ein
  unbestätigter Termin in diesem Fenster nicht gezählt, das Büro fasst also nicht nach.
  Ehrliche Einordnung: schmales Zeitfenster, für geplante Wartung selten — für einen
  SHK-Notdienst aber nicht ausgeschlossen. Vor allem ist es eine **latente Inkonsistenz**, die
  bei künftigen Änderungen falsche Annahmen provoziert.
- **Beleg (ausgeführt am 2026-07-26):** neuer Test `backend/tests/Wm.Tests/ZeitzonenGrenzeTests.cs`
  (2 Fälle). Lauf `dotnet run --project tests/Wm.Tests/Wm.Tests.csproj`:

  ```
  FAIL  Techniker-Übersicht: Termin heute 00:30 Berlin gilt als KOMMEND, nicht als vergangen
        Erwartet: 1, tatsächlich: 0.
  FAIL  Wochen-Digest: unbestätigter Termin heute 00:30 Berlin wird mitgezählt
        Erwartet: 1, tatsächlich: 0.
  273 bestanden, 2 fehlgeschlagen.
  ```

  Die übrigen 273 Tests bleiben grün — der Fehler ist isoliert reproduziert.
- **Korrektur (geplant):** Termin-Zeitpunkte mit derselben Berliner Zeitzone auf den Kalendertag
  abbilden wie `WmTime.Today()` (gemeinsamer Helfer `WmTime.LocalDate(DateTimeOffset)`), an allen
  vier Fundstellen.
- **Status:** offen

### P-03 · ICS-Kalenderfeed unterliegt keinem Rate-Limit
- **Stelle:** `backend/src/Wm.Api/Program.cs:174-179` (Limiter greift nur für `/api/v1/auth*` und
  `/reschedule/*`), Endpunkt `backend/src/Wm.Api/Feed/FeedEndpoints.cs:46`
- **Befund (Bestätigt, per Code-Lesung belegt):** `GET /feed/{token}.ics` ist anonym erreichbar und
  von beiden Limiter-Zweigen ausgenommen (`IsAuthPath`/`IsReschedulePath` treffen nicht zu).
- **Auswirkung:** Token-Erraten ist durch die HMAC-Länge praktisch ausgeschlossen — das ist **nicht**
  das Problem. Das Problem ist die unbegrenzte, anonyme **Last**: jeder Aufruf erzeugt eine
  DB-Abfrage über die Termine. Damit ist der Endpunkt die günstigste DoS-Fläche der Anwendung.
- **Korrektur (geplant):** Feed-Pfad in die bestehende IP-Partition aufnehmen (großzügiges Limit,
  Kalender-Clients pollen legitim alle paar Minuten).
- **Status:** offen

---

### P-07 · Migration 049 hat eine bewusste Audit-Ausnahme entfernt — Regression aus MEINER Phase 5
- **Stelle:** `db/migrations/049_audit_insert_check.sql:8-9` gegen `db/migrations/007_audit_policy_fix.sql:5-8`
- **Befund (Bestätigt, beide Migrationen im Original gelesen):**
  - `003:38` hatte tatsächlich `WITH CHECK (true)`.
  - **`007` hat das bereits 2 Jahre vorher korrigiert** auf
    `WITH CHECK (organization_id IS NULL OR organization_id = current_setting('app.current_org')::uuid)`
    — mit dem ausdrücklichen Kommentar „Systemereignisse ohne Org".
  - Meine `049` ersetzt das durch **nur** `organization_id = current_setting('app.current_org')::uuid`
    und streicht damit die absichtliche `IS NULL`-Ausnahme ersatzlos.
  - **Der Begründungstext meiner eigenen Migration ist sachlich falsch:** dort steht
    „Die Audit-INSERT-Policy war `WITH CHECK (true)`" — das war sie seit `007` nicht mehr.
    Die „Härtung" hat also nichts gehärtet, sondern nur eine Fähigkeit entfernt.
- **Auswirkung:** Heute **latent, nicht akut**. Der `AuditLogger` lässt die `OrganizationId`
  ausnahmslos vom SaveChanges-Interceptor setzen (`AuditLogger.cs:36`), es gibt derzeit **keinen**
  Schreibpfad mit `NULL`-Org — deshalb sind auch alle 280 Integrationstests grün geblieben und der
  Fehler fiel nicht auf. Sobald jedoch ein Systemereignis ohne Org protokolliert werden soll
  (z. B. Kill-Switch betätigt, Migrationslauf, org-übergreifender Wartungsvorgang), scheitert der
  INSERT an der RLS-Policy.
- **Lehre (ehrlich):** Ich habe in Phase 5 nur `003` gesehen und daraus geschlossen, die Policy sei
  noch offen. Ich habe die Migrationskette nicht bis `007` durchgesehen und den Befund nicht
  gegengeprüft — genau der Fehler, den dieser Prüfauftrag aufdecken soll.
- **Korrektur (geplant):** neue Migration `050`, die die `007`-Fassung wiederherstellt
  (`organization_id IS NULL OR …`) und den falschen Begründungstext richtigstellt.
- **Status:** offen

---

## D — Niedrig

### P-06 · E2E-Suite ist auf `master` rot: zwei gleich beschriftete „Freie Rechnung"-Knöpfe
- **Stelle:** `frontend/src/pages/Rechnungen.tsx:33` (Kopfzeilen-Knopf) und `:50`
  (Leerzustand-Aktion, `action={{ label: 'Freie Rechnung' }}`)
- **Befund (Bestätigt, im Basislauf reproduziert):** Der gesammelte E2E-Lauf auf dem
  Ausgangsstand (`330db18`, unverändert) meldet:

  ```
  FEHLER: locator.click: Error: strict mode violation:
  getByRole('button', { name: 'Freie Rechnung' }) resolved to 2 elements
  MATERIAL-RECHNUNG-E2E ROT
  ```

  Eingeführt durch Commit `f24519d` („Design-System Schritt 4a: wiederverwendbare Listen-Zustände"),
  der den Leerzustand mit einem zweiten, **identisch beschrifteten** Knopf ergänzte.
- **Auswirkung:**
  1. **Prozess:** Ein UI-Refactoring hat einen E2E-Test stillschweigend zerbrochen; die
     Projekthistorie führt den Gesamtlauf dennoch als „grün". Der Test ist seither wirkungslos —
     das ist der eigentliche Schaden, nicht der Klick selbst.
  2. **Bedienung/Barrierefreiheit:** Zwei Schaltflächen mit identischem Namen auf einer Seite sind
     auch für Screenreader-Nutzung mehrdeutig.
- **Einordnung (ehrlich):** Das ist **kein** Produktfehler im engeren Sinne — die Anwendung
  funktioniert, beide Knöpfe tun dasselbe. Es ist ein defekter Test plus ein Benennungsproblem.
- **Korrektur (geplant):** Leerzustands-Knopf eindeutig benennen (z. B. „Erste Rechnung anlegen");
  der E2E-Test wird dadurch wieder eindeutig, ohne den Test auf `.first()` aufzuweichen.
- **Status:** offen

### P-04 · `/health/ready` gibt den DB-Zustand anonym preis
- **Stelle:** `backend/src/Wm.Api/Program.cs:329`
- **Befund (Bestätigt, per Code-Lesung belegt):** anonym erreichbar, antwortet 200 bzw. 503 je
  nach DB-Erreichbarkeit.
- **Auswirkung:** Sehr gering — ein Angreifer erfährt lediglich, ob die Datenbank gerade steht.
  Für Container-Orchestrierung ist genau das der Zweck der Probe. Bewusst **nur dokumentiert**,
  kein Änderungsvorschlag: Readiness-Probes hinter Auth zu legen bricht den Betriebsnutzen.
- **Status:** offen (bewusst nicht geändert)
