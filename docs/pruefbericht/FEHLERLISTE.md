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


## A — Kritisch

### P-08 · Mahnung fordert den VOLLEN Rechnungsbetrag trotz Teilzahlung
- **Stelle:** `backend/src/Wm.Infrastructure/Mail/InvoiceReminderService.cs:95-114` (Einzel- UND
  Sammelmahnung, da `RunOverdueRemindersAsync` über `SendDefaultAsync` auf dieselbe Methode geht)
- **Befund (Bestätigt — Abfrage selbst gelesen):** Die Mahn-Abfrage lud
  `Status, DueOn, ReminderLevel, TaxRatePercent, SmallBusiness, OrgFee, Lines` — **keine Zahlungen**.
  Danach `var total = gross + fee`. Die Tabelle `invoice_payment` kam im ganzen Mahnpfad nicht vor,
  obwohl `InvoiceRepository.OpenItemsAsync:204` längst korrekt `gross + fee − paid` rechnet.
- **Fehlszenario (nachgerechnet):** Rechnung brutto 1.190,00 €, Kunde zahlt 1.000,00 € an. Rechnung
  bleibt „gestellt" (offen 190,00 €). Mahnung Stufe 2, Org-Mahngebühr 5,00 €.
  - Erwartet: „Zu zahlender Gesamtbetrag: **195,00 €**"
  - Tatsächlich: „Rechnungsbetrag 1.190,00 € + Mahngebühr 5,00 € = **1.195,00 €**"
- **Auswirkung:** **Falscher Geldbetrag auf einem Dokument, das an die Kundschaft rausgeht** — 1.000 €
  zu viel gefordert. Zahlt der Kunde, entsteht eine Überzahlung, die nirgends auffällt. Das ist der
  schwerste Fund dieser Prüfung: kein Anzeigefehler, sondern eine falsche Forderung nach außen.
- **Korrektur (umgesetzt):** Zahlungssumme in die Abfrage aufgenommen
  (`ctx.InvoicePayments.Where(p => p.InvoiceId == i.Id).Sum(...)`) und
  `total = InvoicePayments.OpenCents(gross + fee, paid)`.
- **Status:** **behoben**

### P-09 · 0-€-Rechnung wird endlos gemahnt und erzeugt Mahngebühren aus dem Nichts
- **Stelle:** `backend/src/Wm.Infrastructure/Mail/InvoiceReminderService.cs` (Mahnschranken),
  Ursache: `backend/src/Wm.Domain/Sales/Invoice.cs:75`
- **Befund (Bestätigt):** `IsFullyPaid(total, paid) => totalCents > 0 && paidCents >= totalCents` ist
  bei `total == 0` immer `false`. Eine 0-€-Rechnung (z. B. Position „Kulanz — kostenfrei", die
  DB erlaubt `unit_price_cents >= 0`) wird also nie „bezahlt". Der Mahnlauf filterte nur auf
  `Status == Issued && DueOn < heute` — **nicht** auf einen offenen Betrag.
- **Fehlszenario (nachgerechnet):** 0-€-Rechnung, gestellt 01.06., Ziel 14 Tage, Org-Gebühr 5,00 €.
  16.06. Stufe 1 (Mahnung über 0,00 €) → 23.06. Stufe 2 ⇒ Gebühr 5,00 € → 30.06. Stufe 3 ⇒ 10,00 €.
  Erwartet: gar keine Mahnung. Tatsächlich: Mahnkette **und eine Forderung von 10,00 € aus dem Nichts.**
- **Korrektur (umgesetzt):** Schranke `if (total <= 0) return NotOverdue` — ist nichts offen, wird
  nicht gemahnt. **Bewusst NICHT geändert:** `IsFullyPaid`. Der Agentenvorschlag lautete
  `total <= 0 || paid >= total`, aber `backend/tests/Wm.Tests/InvoiceTests.cs:102` prüft
  ausdrücklich `IsFullyPaid(0,0) == false` mit dem Kommentar „nichts zu zahlen ⇒ nicht bezahlt".
  Das ist eine bewusste, getestete Entscheidung — ich habe den Schaden behoben, nicht die Semantik
  umgeworfen. Rest-Schönheitsfehler: die 0-€-Rechnung bleibt in den offenen Posten mit 0,00 € stehen.
- **Status:** **behoben** (Rest-Anzeigefehler dokumentiert, siehe VERBESSERUNGEN.md)

### P-10 · „Jetzt abrechnen" doppelt ausgelöst ⇒ dieselbe Vertragsperiode zweimal fakturiert
- **Stelle:** `backend/src/Wm.Infrastructure/Billing/ContractBillingService.cs:67-83` und `:87-141`
- **Befund (BESTÄTIGT — inzwischen per Test nachgestellt, siehe Beleg unten):**
  `BillNowAsync` liest den Vertrag ohne Sperre; `BillOne` erzeugt die Rechnung und setzt erst danach
  `NextInvoiceOn`. Es gibt keinen Nebenläufigkeits-Token (Suche nach `IsRowVersion|IsConcurrencyToken|xmin`
  über `backend/src`: 0 Treffer), kein `FOR UPDATE`, und die Rechnung trägt **keinen Bezug zum Vertrag**
  (`Invoice` hat kein `SourceContractId`) — es gibt also auch keinen Unique-Schlüssel je (Vertrag, Periode).
- **Fehlszenario:** Zwei gleichzeitige `POST /contracts/{id}/invoice` (zwei Tabs, oder Klick während der
  nächtliche Job dieselbe Org abarbeitet): beide lesen `NextInvoiceOn = 2026-08-01`, beide erzeugen eine
  Rechnung über 100,00 €, beide rücken auf 2026-09-01. Ergebnis: **2 Rechnungen, 200,00 €** für einen Monat.
- **Auswirkung:** Doppelte, echte Belastung der Kundschaft; beide Belege sind gestellt, nummeriert und
  laufen in Offene Posten, CSV-Export und Mahnlauf ein. Nur per Storno reparierbar.
- **Korrektur (umgesetzt):** Migration 051 gibt der Rechnung `source_contract_id` +
  `billed_period_start` und darüber einen **eindeutigen Teilindex**
  `UNIQUE (organization_id, source_contract_id, billed_period_start)`. Damit ist die zweite
  Rechnung derselben Periode auf Datenbankebene nicht speicherbar — unabhängig davon, wie viele
  Prozesse es gleichzeitig versuchen. `BillNowAsync` fängt die Verletzung ab und meldet
  „bereits abgerechnet" statt eines Fehlers. Rein additiv: beide Spalten sind NULL-bar,
  Bestandsbelege bleiben unverändert.
- **Beleg:** `ContractDoppelabrechnungTests` (2 Fälle) — stellt den Ausgang des Rennens nach
  (Vertrag zeigt wieder auf die bereits abgerechnete Periode) und prüft, dass genau **eine**
  Rechnung bestehen bleibt; Gegenprobe, dass die reguläre Folgeperiode weiterhin abgerechnet wird.
  Gegengeprüft: mit temporär entferntem Vertragsbezug meldet der Lauf `Failed: 1`.
- **Status:** **behoben**

### P-11 · `startOn` beim Aktivieren völlig ungeprüft ⇒ rückwirkende Massen-Abrechnung
- **Stelle:** `backend/src/Wm.Api/Sales/ContractEndpoints.cs:116-128`;
  `backend/src/Wm.Infrastructure/Repositories/ServiceContractRepository.cs:263-280`
- **Befund (Bestätigt für die fehlende Prüfung):** `ActivateContractRequest(DateOnly? StartOn)` läuft —
  anders als jedes andere Feld — durch **keine** Validierung. `ActivateAsync` übernimmt den Wert als
  `StartOn`, `EndOn = start + TermMonths`, `NextInvoiceOn = start`.
- **Fehlszenario:** Monatsvertrag 100,00 €, 60 Monate, Aktivierung mit `startOn = 2021-01-01`.
  `NextInvoiceOn` liegt in der Vergangenheit ⇒ der Nachtjob rechnet je Lauf eine Periode nach
  (Deckelung ist dokumentiert) und erzeugt über 60 Nächte **60 rückdatierte Rechnungen à 100,00 €**,
  verteilt über fünf Buchhaltungsjahre, mit heute vergebenen Nummern. Nach oben analog: `2199-01-01`
  zählt sofort voll ins ARR, wird aber nie abgerechnet.
- **Korrektur (umgesetzt):** Fenster erzwingen — `startOn` nur zwischen `heute − 90 Tage` und
  `heute + 365 Tage`, sonst 422. Rückdatierung im Rahmen einer Abrechnungsperiode bleibt möglich.
- **Status:** ~~behoben~~ **KORREKTUR durch v2-Prüfung: dieser Fix war nur beschrieben, nie im Code.**
  Siehe **V2-1** weiter unten — die Prüfung hat belegt, dass weder Endpunkt noch `ActivateAsync` je
  ein Fenster hatten. Zudem waren die dokumentierten 90 Tage falsch (hätten die eigenen
  Abrechnungstests gebrochen). Jetzt tatsächlich umgesetzt: Fenster `[heute−18 Mon., heute+12 Mon.]`
  im Endpunkt, mit Test. Der Rest dieses Eintrags bleibt als Beleg für die Fehldokumentation stehen.

### P-12 · Vertragsstatus „Ausgelaufen" wird NIE gesetzt ⇒ MRR/ARR wachsen dauerhaft falsch
- **Stelle:** `backend/src/Wm.Infrastructure/Billing/ContractBillingService.cs:134`;
  `backend/src/Wm.Infrastructure/Repositories/ServiceContractRepository.cs:111-122`
- **Befund (Bestätigt — eigene Suche):** `grep -rn "ContractStatus.Expired"` über `backend/src` findet
  ausschließlich Enum-Definition, Wire-Mapping, PDF-Label und die Übergangstabelle — **keine einzige
  Zuweisung**. Ein ausgelaufener Vertrag ohne Auto-Verlängerung bekommt nur `NextInvoiceOn = null`
  und bleibt `Active`. `RevenueSummaryAsync` filtert aber genau auf `Status == Active`.
- **Fehlszenario:** Jahresvertrag 1.200,00 €, Laufzeit 12 Monate, Start 01.01.2025, keine Verlängerung.
  Ab 2026 erwartet: `ActiveCount 0, ARR 0`. Tatsächlich: `ActiveCount 1, ARR 120000` — **für immer.**
- **Auswirkung:** Reine Auswertung (kein Geld-, kein Datenverlust), aber die zentrale Kennzahl auf dem
  Dashboard driftet mit jedem auslaufenden Vertrag weiter nach oben und wird mit der Zeit wertlos.
- **Korrektur (umgesetzt — zweiter Anlauf):** Neue Methode `ContractBillingService.ExpireEndedAsync(today)`
  setzt zu Beginn jedes Abrechnungslaufs alle aktiven Verträge mit **`EndOn < heute`** auf „ausgelaufen"
  (idempotent). Ergänzend filtert `RevenueSummaryAsync` defensiv auf `EndOn == null || EndOn >= heute`,
  damit auch Verträge korrekt gezählt werden, die nie abgerechnet wurden (stillstehender Job).
  **Mein erster Versuch war falsch** und setzte den Status schon beim vollständigen Abrechnen — das
  hätte laufende Verträge als ausgelaufen markiert. Siehe `TESTPROTOKOLL.md`, Abschnitt 6 (R-1).
- **Status:** **behoben**

### P-13 · Rechnungsnummer kann bei gleichzeitigem „Stellen" eine Lücke bekommen
- **Stelle:** `backend/src/Wm.Infrastructure/Repositories/InvoiceRepository.cs:336-382`
- **Befund (Glaube ich — Code eindeutig, Rennen nicht per Test reproduziert):** `SetStatusAsync` liest
  die Rechnung ungesperrt und prüft `inv.Status != to`, ohne bedingtes UPDATE. Bei zwei gleichzeitigen
  „Stellen"-Aufrufen zieht der zweite nach dem Commit des ersten eine **neue** Nummer; die erste Nummer
  wird überschrieben und existiert nie. Zusätzlich bucht der Materialabgang doppelt.
- **Auswirkung:** Verletzt die im Migrations-Kommentar (`db/migrations/036_invoice.sql:6-8`) zugesicherte
  lückenlose Nummernfolge (GoBD-relevant) und verfälscht den Lagerbestand.
- **Korrektur (umgesetzt):** Der Übergang Entwurf→Gestellt wird jetzt **bedingt beansprucht**,
  BEVOR eine Nummer gezogen wird:
  `UPDATE invoice SET status='issued' WHERE id = @id AND status = 'draft'`. Das trifft genau dann
  eine Zeile, wenn die Rechnung in diesem Moment noch Entwurf ist, und sperrt sie zugleich für den
  Rest der Transaktion. Wer 0 Zeilen trifft, hat das Rennen verloren und bricht ab — **ohne** eine
  Nummer zu verbrauchen und ohne den Materialabgang ein zweites Mal zu buchen.
  Das ist **korrekt durch Konstruktion**: die Bedingung ist Teil des UPDATE, es gibt kein Fenster
  zwischen Prüfen und Schreiben. Ein Rennen-Test ist dafür nicht nötig (und wäre auch kein Beweis).
- **Status:** **behoben**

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
- **Korrektur (umgesetzt):** In der Benutzerverwaltung (Einstellungen → Benutzer) hat jede Zeile
  jetzt „Zurücksetzen"; das Panel verlangt mindestens 10 Zeichen, sperrt den Speichern-Knopf bis
  dahin und weist ausdrücklich darauf hin, dass alle offenen Sitzungen des Betroffenen beendet
  werden. Zusammen mit P-14 (Sitzungswiderruf + Audit) ist der Admin-Reset damit vollständig.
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

---

# TOTALPRÜFUNG v2 — 2026-07-27

Branch: `release/totalpruefung` (aus `master` @ `4dc969a`). Neue Funde, fortlaufend.
**Wichtig vorab:** Der Auftrag verlangt, frühere Ergebnisse — auch die oben — zu
überprüfen. Das hat sofort etwas zutage gefördert (V2-1).

## A/B — Kritisch/Hoch

### V2-1 · P-11 war als „behoben" dokumentiert, der Code-Fix fehlt aber vollständig
- **Stelle:** `backend/src/Wm.Infrastructure/Repositories/ServiceContractRepository.cs:276-281`
  (`ActivateAsync`) und `backend/src/Wm.Api/Sales/ContractEndpoints.cs:116-127` (Aktivieren-Endpunkt).
- **Befund (Bestätigt — Code + Git-Historie gelesen):** Die FEHLERLISTE (P-11) und die
  Commit-Botschaft von `74d97d0` behaupten beide: „`startOn` … Jetzt Fenster heute−90d bis
  heute+365d." Im Code existiert dieses Fenster **nicht**. `ActivateAsync` schreibt
  `start = startOn ?? Today` ungeprüft in `StartOn`, `EndOn = EndOn(start, TermMonths)` und
  `NextInvoiceOn = start`. Das Enum `ActivateContractResult` kennt nur `Ok/NotFound/Forbidden` —
  keinen Ablehnungspfad. Der Diff von `74d97d0` fasst `ServiceContractRepository` nur im Bereich
  `RevenueSummaryAsync` (das war P-12) an, nie `ActivateAsync`. Der P-11-Fix wurde **beschrieben,
  aber nie geschrieben**.
- **Fehlszenario (nachgerechnet):** Büro aktiviert einen 12-Monats-Vertrag mit
  `startOn = 2021-01-01`. `NextInvoiceOn` liegt Jahre in der Vergangenheit ⇒ der Abrechnungs-Job
  holt je Nachtlauf eine Periode nach und erzeugt über viele Nächte rückdatierte Rechnungen mit
  heute vergebenen Nummern. `startOn = 2199-01-01` zählt sofort voll ins ARR, wird aber nie
  abgerechnet. `EndOn` kann < heute liegen ⇒ ein „aktiver" Vertrag ist schon abgelaufen.
- **Auswirkung:** Falsche Rechnungen/Kennzahlen aus privilegierter Eingabe. Kein externer
  Angreifer nötig, aber realer Geld-/Datenintegritätsschaden. Zusätzlich der Prozessschaden:
  ein als erledigt geführter Kritisch-Fund war nie erledigt.
- **Korrektur:** Fenster im Aktivieren-Endpunkt erzwingen (422 bei Verstoß), plus Integrationstest,
  der Ablehnung UND Gegenprobe (gültiges Datum akzeptiert) belegt.
- **Wichtige Zusatzerkenntnis zum Fenster:** Die in P-11 dokumentierten `[heute−90d, heute+365d]`
  wären FALSCH gewesen. Die eigenen Abrechnungstests (`ContractBillingTests`, `ContractPdf…`)
  datieren die Aktivierung 148–208 Tage zurück, um die Perioden-Nachholung zu prüfen — legitimes
  Geschäftsverhalten (Vertrag „zum Jahresanfang" aktivieren). Ein 90-Tage-Fenster hätte genau diese
  Tests gebrochen; das ist vermutlich der Grund, warum der P-11-Fix nie tatsächlich landete. Der
  ECHTE Schaden ist Unfug in Jahres-Größe (Tippfehler „2021"/„2199"). Umgesetztes Fenster deshalb
  **[heute−18 Monate, heute+12 Monate]**: großzügig genug für reales Rückdatieren, eng genug gegen
  mehrjährige Rückwirkung.
- **Status:** behoben (Fenster 18 Mon./12 Mon., Endpunkt + Test).

## C — Mittel

### V2-2 · Wartungsplan: `lastCompletedOn` in der Zukunft stoppt die Aufgabengenerierung
- **Stelle:** `backend/src/Wm.Api/Assets/AssetDtos.cs:131` (`PlanInput.Validate`),
  Weg über `backend/src/Wm.Api/Assets/PlanEndpoints.cs:27-34`.
- **Befund (Bestätigt):** `PlanInput.Validate()` prüft `IntervalMonths` und `PreferredMonth`,
  aber **nicht** `LastCompletedOn`. Der Wert ist Basis der Folge-Fälligkeit
  (`TaskGeneration.ComputeAnchorIndex`, Regel bei gesetztem LastCompletedOn). Der
  Protokoll-Abschluss-Weg (`ProtocolEndpoints.cs:166`) weist ein Zukunfts-`completedOn`
  ausdrücklich ab — der Planpflege-Weg hat dieselbe Gefahr ohne Schranke.
- **Fehlszenario:** Plan mit `intervalMonths=12`, `lastCompletedOn=2999-01-01` ⇒ die nächste
  Aufgabe fällt ~ins Jahr 3000. Für diese Anlage wird **keine** fällige Wartung mehr erzeugt —
  gesetzlich vorgeschriebene SHK-Wartung fällt still aus.
- **Korrektur:** In `PlanInput.Validate()` `LastCompletedOn <= heute` erzwingen (analog
  Protokoll-Abschluss), plus Test.
- **Status:** offen → wird umgesetzt.

### V2-3 · Wartungsplan-Ankermonat driftet einen Monat, wenn kurz nach Berliner Mitternacht angelegt
- **Stelle:** `backend/src/Wm.Domain/Maintenance/Entities.cs:21` (`MaintenancePlan.ToSnapshot`).
- **Befund (Bestätigt):** `CreatedOn` wird als `DateOnly.FromDateTime(CreatedAt.UtcDateTime)`
  gebildet — genau das Anti-Muster, gegen das `WmZone` (Befund P-01) eingeführt wurde.
  `CreatedOn` speist den Fallback-Ankermonat in `TaskGeneration.cs:98` (kein LastCompletedOn,
  kein PreferredMonth).
- **Fehlszenario:** Plan angelegt 2026-08-01 00:30 Berlin (Sommer, UTC+2) ⇒ `UtcDateTime` =
  2026-07-31 22:30 ⇒ `CreatedOn` = 31.07. ⇒ Ankermonat Juli statt August. Bei `intervalMonths=12`
  ist die Wartung dauerhaft einen Monat zu früh verankert.
- **Korrektur:** `WmZone.LocalDate(CreatedAt)` verwenden (`using Wm.Domain.Common;`).
- **Status:** offen → wird umgesetzt.

## D — Niedrig

### V2-4 · Zahlung: `paidOn` ohne Datumsschranke
- **Stelle:** `backend/src/Wm.Api/Sales/InvoiceEndpoints.cs:200` (POST `/invoices/{id}/payments`).
- **Befund (Glaube ich):** `AmountCents` wird geprüft (>0, ≤100 Mio), `req.PaidOn` nicht.
  `req.PaidOn ?? today` wandert ungeprüft in die Zahlung. Ein Zukunfts-/Uralt-Datum landet im
  Buchungssatz und im CSV-Export. Der Bezahlt-Status hängt an der Summe, nicht am Datum ⇒
  begrenzte Auswirkung, daher niedrig.
- **Korrektur:** `PaidOn <= heute` (und optional keine absurde Vergangenheit) im Validator.
- **Status:** offen → wird umgesetzt.

## Als Verbesserung eingeordnet (kein Fehler)

- **ContractStateMachine ohne werfendes `EnsureTransition`** (nur `CanTransition`, anders als die
  vier anderen Zustandsautomaten). Aufrufer prüfen `CanTransition` heute korrekt (Activate/Cancel),
  daher kein aktiver Fehler — defensive Angleichung → `VERBESSERUNGEN.md`.
- **`IsFullyPaid(0,0)==false`** (Domain-Agent-Fund F2) ist die BEWUSSTE Entscheidung aus P-09:
  ein Test schreibt diese Semantik fest, der Schaden wurde stattdessen im Mahnpfad geschlossen
  (`total<=0 ⇒ NotOverdue`). Kein neuer Fehler; Rest-Anzeigefehler bleibt dokumentiert.

---

## Weitere v2-Funde aus den Tiefenprüfungen (Repositories, Infra, Migrationen)

### V2-5 · KRITISCH · Betriebslöschung stürzt ab, sobald ein Betrieb ≥2 Kunden hat — DSGVO/Store-Löschung läuft NIE
- **Stelle:** `db/migrations/047_anonymize_cancel_contracts.sql:18` (`CREATE TEMP TABLE _protos
  ON COMMIT DROP`, nie gedroppt) im Zusammenspiel mit `db/migrations/053_org_deletion.sql:62-64`
  (`FOR kunde … LOOP PERFORM anonymize_customer(kunde)`), aufgerufen über
  `backend/src/Wm.Infrastructure/Auth/OrgDeletionService.cs` → `MaintenanceJobs.RunDueOrgDeletionsAsync`.
- **Befund (Bestätigt — auf Wegwerf-DB reproduziert):** `anonymize_customer` legt je Aufruf
  `CREATE TEMP TABLE _protos ON COMMIT DROP` an. `ON COMMIT DROP` verwirft die Tabelle erst beim
  COMMIT — die Schleife in `anonymize_organization` läuft aber in EINER Transaktion (plpgsql-Funktion,
  kein Zwischen-COMMIT möglich). Der zweite Kunde trifft dieselbe `CREATE TEMP TABLE _protos` ⇒
  **`ERROR: relation "_protos" already exists` (42P07)**, die ganze Transaktion rollt zurück.
- **Reproduktion (belegt):** Wegwerf-DB, Org mit zwei Kunden, `SELECT anonymize_organization(org)` ⇒
  ```
  ERROR:  relation "_protos" already exists
  CONTEXT: … PL/pgSQL function anonymize_customer(uuid) line 9 … anonymize_organization(uuid) line 13
  ```
- **Fehlszenario:** „Meier GmbH" mit Kunden Erika + Hans fordert die Löschung an, 30 Tage Frist läuft
  ab. Der Nachtjob ruft `anonymize_organization`; Kunde 1 wird anonymisiert, Kunde 2 wirft 42P07, alles
  rollt zurück. `ForEachOrg` fängt den Fehler, loggt „übersprungen" und macht weiter. Der Betrieb wird
  **nie** anonymisiert — Nacht für Nacht derselbe Absturz. Die gesetzlich zugesagte Löschung
  (Apple 5.1.1(v)/Google User-Data, der ERKLÄRTE Zweck des Features) passiert nie; Personendaten
  bleiben unbegrenzt. Die SQL-Testsuite anonymisiert je Transaktion nur EINEN Kunden — die
  Schleifen-Wiederverwendung wurde nie geprüft.
- **Korrektur:** `anonymize_customer` re-entrant machen — `DROP TABLE IF EXISTS _protos;` als erste
  Anweisung (neue Migration 054, `CREATE OR REPLACE FUNCTION`). Plus SQL-Test mit ≥2 Kunden je Org.
- **Status:** offen → wird zuerst umgesetzt.

### V2-6 · HOCH · Gelöschte Anlage erzeugt weiter Wartungsaufgaben (Plan bleibt aktiv)
- **Stelle:** `backend/src/Wm.Infrastructure/Repositories/AssetsRepository.cs:210` (`DeleteAssetAsync`),
  `PlanRepository.cs` (`ActivePlanIdsAsync`), `Jobs/MaintenanceJobs.cs`.
- **Befund (Bestätigt — Code):** `DeleteAssetAsync` setzt `DeletedAt` und löst Vertrags-Anlagen-Links
  (F12), deaktiviert aber NICHT den `MaintenancePlan` der Anlage. `ActivePlanIdsAsync` liefert alle
  `IsActive`-Pläne ohne `asset.DeletedAt`-Filter; der Cron erzeugt weiter `maintenance_task`-Zeilen
  für die gelöschte Anlage. Diese Aufgaben tauchen sogar in der Büroliste auf.
- **Korrektur:** In `DeleteAssetAsync` in derselben Transaktion den Plan deaktivieren
  (`MaintenancePlans.Where(p => p.AssetId == id).ExecuteUpdate(IsActive=false)`), plus Integrationstest.
  Zusätzlich `PlanRepository.UpsertAsync` um `a.DeletedAt == null` ergänzen (V2-9).
- **Status:** offen → wird umgesetzt.

### V2-7 · MITTEL · Foto-Freeze-Trigger ohne `FOR SHARE` (Race, den 009 für Prüfpunkte schon schloss)
- **Stelle:** `db/migrations/031_protocol_photo_assign.sql:26` (`forbid_photo_change_when_frozen`).
- **Befund (Glaube ich):** Der Trigger liest `protocol.status` ohne Sperre; der Geschwister-Trigger
  `forbid_item_change_when_frozen` wurde in `009_freeze_race_fix.sql:14` genau dafür mit `FOR SHARE`
  gehärtet. Unter READ COMMITTED kann ein Foto zu einem gleichzeitig eingefrorenen Protokoll
  durchrutschen ⇒ Revisionsschutz gebrochen.
- **Korrektur:** `SELECT status … FROM protocol … FOR SHARE` (neue Migration).
- **Status:** offen.

### V2-8 · MITTEL · Vertrags-Ablauf-Erinnerung sendet SMTP INNERHALB der Transaktion
- **Stelle:** `backend/src/Wm.Infrastructure/Billing/ContractReminderService.cs:27-68`.
- **Befund (Glaube ich):** Der ganze Ablauf ist ein `InTxAsync`; `mail.SendAsync` feuert im Tx, dann
  `RenewalRemindedOn` + Commit. Scheitert der Commit nach erfolgreichem Versand ⇒ Doppel-Erinnerung
  beim nächsten Lauf; zusätzlich hält die Tx (und Zeilensperren) über den SMTP-Roundtrip. Der
  `InvoiceReminderService` macht es bewusst andersherum (senden, dann in EIGENER Tx persistieren).
- **Korrektur:** Versand aus der Tx ziehen (lesen → senden → in kurzer zweiter Tx persistieren).
- **Status:** offen.

### V2-9 · MITTEL · Kein Unique auf `maintenance_plan(asset_id)`, aber `SingleOrDefault` ⇒ Dauerhaft-500 bei Race
- **Stelle:** `backend/src/Wm.Infrastructure/Repositories/PlanRepository.cs:15,35,38`.
- **Befund (Glaube ich):** Invariante „höchstens ein Plan je Anlage" ist nur durch nicht-eindeutigen
  Index `ix_plan_org_asset` (016) abgesichert. Zwei gleichzeitige `UpsertAsync(assetId)` sehen beide
  `null` und legen je einen Plan an ⇒ zwei aktive Pläne ⇒ jeder spätere `GetActiveByAssetAsync`/
  `UpsertAsync` wirft `InvalidOperationException` (SingleOrDefault bei 2 Zeilen) ⇒ HTTP 500, bis
  jemand die DB manuell aufräumt; Aufgabengenerierung doppelt.
- **Korrektur:** partielles/volles `UNIQUE INDEX` auf `maintenance_plan(asset_id)` (aktive Pläne) +
  `UpsertAsync` gegen Konflikt absichern. Plus `a.DeletedAt == null`-Prüfung (V2-6-Verbund).
- **Status:** offen.

### V2-10 · MITTEL · Rechnung aus Angebot: Check-then-insert ohne DB-Rückhalt ⇒ Doppelrechnung möglich
- **Stelle:** `backend/src/Wm.Infrastructure/Repositories/InvoiceRepository.cs:98-100` (`CreateAsync`).
- **Befund (Glaube ich):** `AnyAsync(SourceQuoteId == qid && Status != Cancelled)` unter READ
  COMMITTED; zwei gleichzeitige „Rechnung aus Angebot Q" sehen beide `false`, legen beide einen
  Entwurf an. Es gibt `UNIQUE(org, number)`, aber KEINEN Unique auf `source_quote_id`. Beide Entwürfe
  können gestellt werden ⇒ Kunde für dasselbe Angebot zweimal berechnet.
- **Korrektur:** partieller `UNIQUE INDEX` auf `invoice(organization_id, source_quote_id)` WHERE
  `source_quote_id IS NOT NULL AND status <> 'cancelled'`, Verletzung als „Angebot bereits berechnet".
- **Status:** offen.

### V2-11 · NIEDRIG · `PlanRepository.UpsertAsync` legt Plan für gelöschte Anlage an
- **Stelle:** `backend/src/Wm.Infrastructure/Repositories/PlanRepository.cs:35`.
- **Befund (Bestätigt):** Existenzprüfung `AnyAsync(a => a.Id == assetId)` ohne `a.DeletedAt == null`.
  Ein Plan kann für eine soft-gelöschte Anlage (re)aktiviert werden und speist dann V2-6.
- **Korrektur:** `&& a.DeletedAt == null` ergänzen (mit V2-6/V2-9 zusammen).
- **Status:** offen.

---

## Umsetzungsstand — Batch 1 (Sicherheit/Datenintegrität zuerst)

Belegt grün: `Wm.IntegrationTests` (42 betroffene Tests, u. a. Vertrag/Anlage/Betriebslöschung/
Abrechnung/PDF) **42/0**; Unit-Runner **288/0**; Build **0 Warnungen**.

| Fund | Schwere | Status | Beleg |
|---|---|---|---|
| V2-5 · Betriebslöschung crasht (≥2 Kunden) | KRITISCH | **behoben** | Migration 054 (re-entrant), `BetriebLoeschenTests` 3-Kunden-Fall; auf Wegwerf-DB rot→grün reproduziert |
| V2-1 · Vertrag `startOn` ungeprüft (P-11 nie umgesetzt) | HOCH | **behoben** | Fenster 18 Mon./12 Mon., `ContractEndpointsTests` (Ablehnung + Rückdatier-Gegenprobe) |
| V2-6 · gelöschte Anlage generiert Aufgaben | HOCH | **behoben** | Plan-Deaktivierung + Defense-in-depth, `AssetEndpointsTests` |
| V2-2 · Plan `lastCompletedOn` Zukunft | MITTEL | **behoben** | Guard + `AssetEndpointsTests` (Ablehnung + Gegenprobe) |
| V2-3 · Ankermonat UTC/Berlin-Drift | MITTEL | **behoben** | `WmZone.LocalDate` in `Entities.ToSnapshot` |
| V2-11 · Plan-Upsert für gelöschte Anlage | NIEDRIG | **behoben** | `a.DeletedAt == null` in `UpsertAsync` |

**Noch offen (nächste Batches):** V2-4 (Zahlung `paidOn`), V2-7 (Foto-Freeze `FOR SHARE`),
V2-8 (Vertrags-Erinnerung SMTP in Tx), V2-9 (Unique `maintenance_plan(asset_id)`),
V2-10 (Unique `invoice(source_quote_id)`).

---

## Umsetzungsstand — Batch 2 (restliche v2-Funde)

| Fund | Schwere | Status | Beleg |
|---|---|---|---|
| V2-9 · kein Unique `maintenance_plan(asset_id)` | MITTEL | **behoben** | Migration 055; auf Wegwerf-DB: zweiter Plan ⇒ `duplicate key … ux_plan_asset`; `UpsertAsync` fängt 23505 ab und lädt den bestehenden Plan |
| V2-10 · kein Unique `invoice(source_quote_id)` | MITTEL | **behoben** | Migration 055 (Teilindex, `status<>'cancelled'`); `CreateAsync` fängt 23505 als „Angebot bereits berechnet"; App-Weg bereits durch `InvoiceEndpointsTests` gedeckt |
| V2-7 · Foto-Freeze-Trigger ohne `FOR SHARE` | MITTEL | **behoben** | Migration 056 (`FOR SHARE`, wie 009 für Prüfpunkte); Einzelfall durch `protocol_freeze`-SQL-Test gedeckt |
| V2-8 · Vertrags-Erinnerung SMTP in der Tx | MITTEL | **behoben** | `ContractReminderService` in 3 Schritte zerlegt: lesen (Tx) → senden (ohne Tx) → markieren (2. Tx, `ExecuteUpdate`, idempotent) |
| V2-4 · Zahlung `paidOn` ohne Schranke | NIEDRIG | **behoben** | Validator `paidOn <= heute`; `PaymentEndpointTests` (Ablehnung + Gegenprobe) |

Damit sind **alle 11 v2-Funde** aus Etappe A (Pässe 1–3) behoben. Migrationskette 054–056 wendet
sauber empty→current an (auf Wegwerf-DB verifiziert).

---

## Etappe A · Pass 5 (Frische-Augen-Regression, „Fehler kommen in Familien")

Mustersuche nach denselben Fehlerklassen wie oben. Ergebnisse:

### V2-12 · NIEDRIG · V2-3-Familie: UTC-statt-Berlin-Kalendertag an fünf weiteren Stellen
- **Stellen:** `Auth/OrgDeletionService.cs:69`, `Pdf/ProtocolPdfService.cs:80`,
  `Pdf/ContractPdfService.cs:43`, `Pdf/QuotePdfService.cs:53`, `Pdf/InvoicePdfService.cs:54`.
- **Befund (Bestätigt):** Alle bildeten einen Kalendertag mit `DateOnly.FromDateTime(x.UtcDateTime)`
  statt `WmZone.LocalDate(x)` — dasselbe Anti-Muster wie V2-3/P-01. Die PDF-Stellen zeigen
  „erstellt/abgeschlossen am" auf kundenseitigen Belegen (nahe Mitternacht ein Tag daneben);
  `OrgDeletionService` berechnet die **Löschfrist** aus dem UTC-Tag, VERGLEICHT sie aber gegen den
  Berlin-Tag (`ExecuteIfDueAsync`) — eine echte Inkonsistenz (Frist um einen Tag verschoben, wenn
  der Antrag kurz nach Berliner Mitternacht kommt).
- **Korrektur:** alle fünf auf `WmZone.LocalDate(...)` umgestellt. Danach: keine
  `FromDateTime(…UtcDateTime)`-Stelle mehr in `backend/src` — Familie geschlossen.
- **Status:** behoben.

### Weitere Familien geprüft — sauber
- **V2-5-Familie (`CREATE TEMP TABLE _protos ON COMMIT DROP` in einer Schleife):** nur
  `anonymize_customer` (jetzt re-entrant, 054) wird von `anonymize_organization` in einer Schleife
  gerufen. Keine andere schleifengerufene Funktion legt eine gleichnamige TEMP-Tabelle an.
- **V2-8-Familie (Mailversand INNERHALB `InTxAsync`):** außer dem behobenen
  `ContractReminderService` sendet keine weitere Stelle im Tx-Block. `InvoiceReminderService`
  trennt Senden und Persistieren bereits bewusst; `TechnicianMessageRepository.SendAsync` ist ein
  reiner DB-Schreibvorgang (keine E-Mail).
- **V2-9/V2-10-Familie (Check-then-insert ohne Unique-Rückhalt):** die übrigen `AnyAsync`-Prüfungen
  sind FK-/Existenzprüfungen (Kunde/Techniker existiert) — ein Rennen ergibt dort nur eine gültige
  Id, keine Doppelanlage. Die beiden Eindeutigkeits-Rennen (Angebot→Rechnung, Plan je Anlage) sind
  mit 055 geschlossen.

---

## Etappe C — Frontend-Tiefenprüfung (Funde)

### FE-1 · HOCH · Gleicher `['tasks']`-Schlüssel, andere Abruffunktion — DATEIÜBERGREIFEND (Z-34-Familie)
- **Stelle:** `frontend/src/pages/Aufgaben.tsx:36-37` (Overlay) gegen `Dashboard/Plan/Heute/Einsatzplan` (roh).
- **Befund (Bestätigt):** `Aufgaben` holte `['tasks']` mit `cachedTaskList().then(offlineTasks.overlay)`
  (legt den Offline-Outbox-Overlay über die Liste), die vier anderen Seiten mit `cachedTaskList`
  (roh). Gleicher React-Query-Schlüssel ⇒ wer zuerst lädt, bestimmt, was im geteilten Cache steht.
  Der bestehende `GleicherQueryKey`-Wächter prüfte nur INNERHALB einer Datei UND übersah
  Pfeilfunktions-`queryFn` komplett — deshalb blieb genau das unentdeckt.
- **Fehlszenario:** Disponent verschiebt offline eine Aufgabe in „Aufgaben" (Overlay zeigt den neuen
  Slot). Wechsel auf „Einsatzplan/Plan": die holen `['tasks']` roh und überschreiben den geteilten
  Cache ⇒ die Verschiebung scheint verloren (ist nur in der Outbox). Andersherum zeigen die
  Board-Seiten den noch nicht synchronisierten Overlay als echten Serverstand — bei späterer
  Ablehnung (Terminkonflikt) eine Phantom-Buchung.
- **Korrektur:** Eigener Schlüssel `['tasks','overlay', taskSync.pending]` für die Aufgaben-Seite
  (bleibt Präfix `['tasks']` ⇒ `invalidateQueries(['tasks'])` frischt beides). Der geteilte
  `['tasks']`-Cache bleibt roh und konsistent. **Zusätzlich** den statischen Wächter gehärtet:
  Pfeilfunktions-`queryFn` bekommen einen eigenen Fingerabdruck, sodass Bezeichner-vs-Pfeil-Divergenz
  auf gleichem Schlüssel auffällt.
- **Status:** behoben.

### FE-2 · MITTEL · V2-3-Familie im Frontend: „heute" als UTC-Tag statt lokalem Tag
- **Stellen:** `lib/dunning.ts` (`isOverdue`), `pages/Rechnungen.tsx`, `pages/OffenePosten.tsx`,
  `components/ZahlungenSektion.tsx` (Zahldatum-Vorbelegung), `pages/VertragDetail.tsx` (StartOn-Vorbelegung).
- **Befund (Bestätigt):** `new Date().toISOString().slice(0,10)` liefert im Fenster 00:00–02:00
  Ortszeit den VORTAG. Folge: eine gestern fällige Rechnung gilt nicht als überfällig (der
  „Mahnen"-Knopf verschwindet), Zahl-/Vertragsdaten werden auf den Vortag vorbelegt. Der Helfer
  `localDay()` (lokaler Tag) existierte längst und wurde hier nicht genutzt.
- **Korrektur:** alle fünf auf `localDay(new Date())` bzw. `localDay(today)` umgestellt. (Die
  verbleibenden `toISOString().slice(0,10)` stehen nur in `mock*.ts` — Testdaten, bewusst so.)
- **Status:** behoben.

### FE-3 (Design B1) · MITTEL · Undefiniertes Farbtoken ⇒ farbloser Warnbanner
- **Stelle:** `pages/OffenePosten.tsx` (Sammel-Mahnung-Teilausfall-Banner).
- **Befund (Bestätigt):** `border-(--color-due) text-(--color-due)` — `--color-due` ist NIRGENDS
  definiert (die Alias-Ebene kennt nur `--color-warn = --status-due`). Bei teilweisem Mahn-Fehlschlag
  (`failed>0`, nicht total) rendert der Banner rahmen-/farblos — ausgerechnet der Zustand „einige
  Mahnungen fehlgeschlagen", der auffallen MUSS.
- **Korrektur:** `--color-warn` (amber) verwenden.
- **Status:** behoben.

### Design/UX/A11y-Funde (Etappe C, Bericht) — noch offen, in GERAETE-CHECKLISTE nachgetragen
Der Design-Durchgang gegen die projekteigenen UI-Regeln fand weitere ECHTE, aber nicht
datenkritische Punkte (Ladeskelett statt Text auf Aufgaben/Einsatzplan/Auswertungen; „Erneut
versuchen" fehlt auf Einsatzplan/Auswertungen; „Filter zurücksetzen" fehlt auf Aufgaben;
Dashboard zeigt beim Laden/Fehler stilles „0"; schmutziges Formular geht bei Klick außerhalb
verloren in Kunden/Vertrag-Dialogen; Mandant nicht in der App-Hülle sichtbar; diverse
Politur). Diese sind in `GERAETE-CHECKLISTE.md` als Zustandsmatrix + Restliste festgehalten und
werden in Etappe B/C-Politur abgearbeitet.

---

## Zyklus 1 — Frontend-Tiefenprüfung (Totalprüfung v4, 2026-07-27)

Ganze `frontend/src/**`-Fläche paketweise durch 5 Subagenten (pages ×2, api, lib,
components+auth) durch die Brillen Logik/Sicherheit/Daten geprüft. Jeder Fund unten
hat GENAU EINEN Endzustand: **behoben** / **kein-Fehler** (verifiziert unkritisch) /
**entscheidung-nötig**. Belegt: `tsc -b` grün, Vitest 250 grün nach jeder Charge.

### A — Kritisch
| ID | Ort | Befund | Endzustand |
|---|---|---|---|
| FE-K1 | `auth/AuthContext.tsx`, `api/offlineReads.ts`, `lib/idb.ts`, `api/offline.ts` | **Tenant-Isolation:** logout/becomeAnonymous leerten nur den Query-Cache, NICHT IndexedDB (reads/assets/Entwürfe/Fotos/Outboxen). Nächster Nutzer am Gerät konnte offline Kunden-/Aufgabenliste + Rolle der Vorsitzung lesen; Outbox flushte unter neuer Anmeldung. Von 3 Audits unabhängig bestätigt. | **behoben** (Identitätswechsel→voller Offline-Wipe, Sync-Pause beim Sitzungswechsel; Test `idb.test.ts`) |

### B — Hoch
| ID | Ort | Befund | Endzustand |
|---|---|---|---|
| FE-H1 | `auth/AuthContext.tsx:102` | logout awaitet authApi.logout() ohne try/catch → Netzfehler übersprang lokales Abmelden | **behoben** (try/catch) |
| FE-H2 | `api/index.ts:36` | useReal fail-open: Mock-App bei fehlendem VITE_API_MODE | **behoben** (Prod-Mock-Warnung; Dockerfile.frontend setzt real → real-Deploy nicht betroffen) |
| FE-H3 | `api/http/client.ts:45` | kein refresh-and-retry auf 401 | **kein-Fehler** (proaktiver 12-min-Refresh-Timer im AuthContext erneuert vor Ablauf; bewusste Architektur) |
| FE-H4 | `components/MaterialPicker.tsx`, `components/WartungsFotos.tsx` | fehlender isError-Zweig → Ladefehler sah aus wie „leer" | **behoben** |

### C — Mittel
| ID | Ort | Befund | Endzustand |
|---|---|---|---|
| FE-M1 | `api/http/client.ts:116/179` | JSON.parse ohne Guard auf 2xx | **behoben** (`parseOkBody`→ApiError) |
| FE-M2 | `pages/Techniker.tsx:50` | Division durch capacityPerWeek==0 → Infinity%/NaN% | **behoben** (hasCapacity-Guard + Hinweis) |
| FE-M3 | `pages/Plan.tsx:107` | Techniker-Query ohne Lade/Fehler → Fehler als „keine Techniker" | **behoben** |
| FE-M4 | `pages/LagerDetail.tsx:176` | save-Mutation ohne isError | **behoben** |
| FE-M5 | `pages/Kunden.tsx:230/195` | Formular create/update + Löschen ohne Fehler-Feedback | **behoben** |
| FE-M6 | `pages/Aufgaben.tsx:76` | starten() try/finally ohne catch | **behoben** (Aktionsfehler-Banner) |
| FE-M7 | `lib/useModalA11y.ts:16/24` | Fokus nicht in Dialog geholt (Falle umgehbar); fixed-pos aus Tab-Zyklus | **behoben** |
| FE-M8 | `api/http/httpApis.ts:444` | completedOn aus Gerätezeit statt Berlin (Basis Folge-Fälligkeit) | **behoben** (`berlinDay()` Intl, Test) |

### D — Leicht
| ID | Ort | Befund | Endzustand |
|---|---|---|---|
| FE-L1 | `components/ListStates.tsx:39/49` | Aktions-Knöpfe ohne type=button → Submit in Formularen | **behoben** |
| FE-L2 | `pages/VertragDetail.tsx:139` | billNow-Banner las stale c.nextInvoiceOn | **behoben** (billNow.data) |
| FE-L3 | `pages/Verkaufschancen.tsx:103` | Status-select nicht disabled während pending | **behoben** |
| FE-L4 | `Send{Document,Reminder}Dialog.tsx` | E-Mail-Regex ohne Domain-Punkt („a@b") | **behoben** |
| FE-L5 | `pages/Protokoll.tsx:295` | addPhoto try/finally ohne catch | **behoben** |
| FE-L6 | `pages/Rechnungen.tsx`, `pages/Vertraege.tsx` | Kundensuche ohne isError | **behoben** |
| FE-L7 | `pages/Einstellungen.tsx:1029` | requestDeletion sendet ungetrimmt (Gate trimmt) | **behoben** |
| FE-L8 | `components/UnterschriftCanvas.tsx:15` | kein Resize-Listener → Signatur nach Rotation versetzt | **behoben** (ResizeObserver, nur solange leer) |
| FE-L9 | `lib/money.ts:5/13` | Math.round vs Backend AwayFromZero bei NEGATIVEN Cent | **behoben** (`roundHalfAwayFromZero`, Test) |
| FE-L10 | `lib/reminderLeadDays.ts:10` | Number akzeptierte „0x10"/„1e1" | **behoben** (nur Dezimalziffern, Test) |
| FE-L11 | `pages/{AngebotDetail,RechnungDetail,KundenDetail,VertragDetail,LagerDetail}.tsx` | Ladefehler als „nicht gefunden" getarnt, kein Retry | **behoben** (Skelett + LoadError, 404 getrennt) |
| FE-L12 | `pages/Einstellungen.tsx` (Datenaufbewahrung/Aktivitätsprotokoll/Benutzer) | Fehler ohne Retry bzw. gar kein Fehlerzustand | **behoben** |
| FE-L13 | `pages/{Auswertungen,KundenDetail}.tsx` | reiner Tagesdatum als UTC geparst, lokal angezeigt → Tagesrutsch westlich Berlins | **behoben** (Anzeige in UTC) |
| FE-L14 | `pages/Einsatzplan.tsx` (Vier-Zustände-Umbau) | „Keine aktiven Techniker" erschien neben LoadError | **behoben** |
| FE-L15 | `components/ErrorBoundary.tsx:18` | nur console.error, keine Fern-Telemetrie | **behoben** (auf Nutzer-Freigabe): anonymer, rate-limitierter `POST /api/v1/client-errors` LOGGT die Meldung serverseitig (keine DB/PII-Ablage); ErrorBoundary meldet best-effort. Tests: 2 Integration (204 anonym) + 2 Vitest (Reporter). |
| FE-L16 | `pages/AngebotDetail.tsx:154` | Array-Index als key für editierbare Positionszeilen | **kein-Fehler** (Eingaben voll kontrolliert über `lines`-State; Splice reordert korrekt, kein DOM-Zustandsverlust) |
| FE-L17 | `lib/plan.ts:65` (slotIso/localDay) | Geräte-Zeitzone als Berlin-Ersatz in der Techniker-Tagesansicht | **kein-Fehler** (bewusste Technikerzeit-Sicht, DE-only Nutzerbasis Gerät==Berlin; persistenz-relevanter Pfad completedOn ist mit `berlinDay` fest auf Berlin — FE-M8) |
| FE-L18 | diverse Anzeige-Formatter (Aufgaben fmtSlot, Einsatzplan today0) | toLocale* ohne timeZone Europe/Berlin | **kein-Fehler** (reine Anzeige, Gerät==Berlin für DE-Nutzer; datenwirksame Tage sind Berlin-fest) |

**Offene Frage (entscheidung-nötig, FE-L15):** Soll ein Client-seitiges Fehler-Reporting
(z. B. ein `/client-errors`-Endpoint) gebaut werden, damit Render-Abstürze auf Feldgeräten
diagnostizierbar werden? Beim selbstgehosteten Einzelbetrieb ohne Telemetrie-Dienst ist das
eine bewusste Produktentscheidung, kein reiner Bugfix.

---

## Zyklus 1 — Etappe D (Android baubar), 2026-07-27

| ID | Ort | Befund | Endzustand |
|---|---|---|---|
| AND-1 | `frontend/android/app/build.gradle:36` | **Android-Debug-Build brach ab** („A problem occurred evaluating project ':app'. Value is null") unter AGP 8.13/Gradle 8.14. Ursache: Inline-Groovy `versionCode (System.getenv('WM_VERSION_CODE') ?: '1') as Integer`. | **behoben** — Version als eigene defs + `Integer.parseInt`. BELEGT: `:app:assembleDebug` BUILD SUCCESSFUL, `app-debug.apk` 4,4 MB (de.wartungsmanager.app, minSdk 24/target 36, launchbare MainActivity). |

**Umgebungs-Korrektur (Bestätigt):** Die frühere Annahme „Android-Build durch Egress
(dl.google.com 403) blockiert" ist **überholt**. In dieser Umgebung: Android-SDK 36 unter
`/opt/android-sdk`, JDK 21, Egress zu dl.google.com (302) und Maven funktionieren; der volle
Gradle-Lauf (90 Tasks) lädt Distribution + Abhängigkeiten und baut das APK durch.

**Tablet:** Capacitor rendert die responsive Web-App in der System-WebView; keine
Orientierungs-/Größen-Sperre im Manifest → Tablet + Hoch/Querformat sind durch die responsive
Oberfläche (375–1440 px geprüft) abgedeckt. Kein tabletspezifischer Build nötig.

**Signing:** Konzept steht (build.gradle liest keystore.properties bzw. WM_KEYSTORE_*-Env;
`docs/ANDROID-RELEASE.md`). Kein Keystore erzeugt — Schlüsselverlust ist unumkehrbar, das ist
eine Halte-Ausnahme (Nutzerentscheidung nötig: Name + Passwort-Verwahrung).

---

## Zyklus 1 — Deploy/Ops-Tiefenprüfung (Totalprüfung v4, 2026-07-27)

Subagent über `deploy/**` (Dockerfiles, Compose, bash), `docker-compose.yml`, dev-Skripte,
`.dockerignore`. 7 Funde, alle behoben. `backup.sh`/`migrate.sh` waren vorab known-good (nicht erneut).

| ID | Ort | Schwere | Befund | Endzustand |
|---|---|---|---|---|
| OPS-1 | `deploy/offsite-sync.sh:50` | **hoch** | Default `OFFSITE_MODE=sync`: bei leerem lokalem `/backups` (Mount-/Rotationsfehler) spiegelt `rclone sync` die Leere und LÖSCHT alle Off-Site-Kopien; der Gegenzähler greift erst NACH dem Löschen und nur bei lokal>0. | **behoben** — Vorab-Guard: leeres Quellverzeichnis bricht den sync ab (Dump- UND WAL-Set). |
| OPS-2 | `deploy/compose.prod.yml:163` | mittel | Backup-Healthcheck nutzt `$(…)` unescaped → Compose interpoliert beim Parsen, Kommando-Substitution zerbricht → Healthcheck greift nie korrekt. | **behoben** — `$$` (literales `$` an die Shell). |
| OPS-3 | `deploy/compose.prod.yml:192` | mittel | Off-Site-Dienst schluckt Fehler zu Exit 0, KEIN Healthcheck → dauerhaft scheiternder Spiegel zeigt „Up" (dieselbe Unsichtbarkeits-Klasse wie Z-11 beim Backup). | **behoben** — Erfolgsmarke `/state/.last-success` in offsite-sync.sh + Healthcheck (50 h) + `offsite_state`-Volume. |
| OPS-4 | `docker-compose.yml:9` | mittel | Dev-Postgres (triviales Passwort) auf `0.0.0.0:5432`, ebenso Mailpit 1025/8025 — im lokalen Netz erreichbar. | **behoben** — an `127.0.0.1` gebunden. |
| OPS-5 | `deploy/compose.prod.yml:175` | mittel | Off-Site-Dienst `rclone/rclone:latest` — einziges ungepinntes Image (Supply-Chain/Drift). | **behoben** — auf `1.68` gepinnt. |
| OPS-6 | `deploy/smoke-test.mjs:49` | leicht | Smoke-Test legt je Lauf eine Wegwerf-Org + Datensätze an, löscht sie nie → Junk-Mandanten häufen sich (README zeigt auf Prod-Domain). | **behoben** — Selbst-Aufräumen: Org am Ende zur Löschung vormerken (30-Tage-Anonymisierung); Fehlschlag macht Smoke-Test nicht rot. |
| OPS-7 | `.dockerignore:12` | leicht | `**/*.sql.gz` ausgeschlossen, aber NICHT `**/*.sql.gz.age` — ein verschlüsselter Dump käme in den Build-Kontext. | **behoben** — `*.sql.gz.age`, `*.jks`, `keystore.properties` ergänzt. |

Syntax belegt: `sh -n offsite-sync.sh` OK, `node --check smoke-test.mjs` OK, YAML beider Compose-Dateien parst.

---

## Zyklus 2 — adversarische Re-Review der eigenen Runde-1-Fixes (2026-07-27)

5 Subagenten über die 48 in Runde 1 geänderten Codedateien, gezielt auf NEU eingeschleppte
Fehler/Regressionen. Ergebnis: Frontend-Seiten 0, lib/http 1 (leicht), Deploy 0, Backend 1,
Tenant-Isolation 2 (kritisch/hoch) + 2 Folge. Alle behoben.

| ID | Ort | Schwere | Befund (eigener Runde-1-Fix) | Endzustand |
|---|---|---|---|---|
| Z2-1 | `auth/AuthContext.tsx` (reconcileIdentity) | **kritisch** | Wipe-Entscheidung hing an `loadMe()` — einem cache-gestützten, fehl-offenen /me-Read: bei /me-Fehler `null` → Wipe übersprungen; bei Netzfehler ALTER gecachter `me` → `me.id===lastIdentity` (alt===alt) → Wipe bei echtem Wechsel verpasst. Tenant-Bleed die ganze Sitzung. | **behoben** — Identität jetzt AUTORITATIV aus dem JWT-`sub` (`lib/jwt.ts subjectFromJwt`, kein Cache), reconcile VOR loadMe. Test `jwt.test.ts`. |
| Z2-2 | `auth/AuthContext.tsx` (restore-Effect) | hoch | Der Wiedereinstieg beim Laden pausierte den Auto-Sync NICHT (anders als login/logout) → Fenster, in dem die Outbox unter der frisch wiederhergestellten Sitzung flusht, bevor die Identität abgeglichen ist. | **behoben** — `pauseOfflineSync()` am Effect-Start, `resume` im finally. |
| Z2-3 | `auth/AuthContext.tsx` (keep:['session']) | leicht | Bei echtem Wechsel schrieb `loadMe` das neue `me` in 'reads', das der Wipe danach sofort löschte → nach Offline-Reload keine Rolle bis zum nächsten /me. | **behoben** — reconcile (Wipe) läuft jetzt VOR loadMe, das neue me überlebt. |
| Z2-4 | `Wm.Infrastructure/Auth/UserService.cs` (Letzter-Admin-Guard) | mittel | Der Kommentar behauptete Wettlauf-Schutz, aber `InTxAsync` läuft READ COMMITTED: zwei gleichzeitige gegenseitige Admin-Degradierungen (Write-Skew) kämen beide durch → Betrieb ohne Admin. | **behoben** — transaktionsgebundener `pg_advisory_xact_lock` je Betrieb serialisiert Rollen-/Aktiv-Änderungen; der zweite zählt nach dem Commit des ersten und wird korrekt geblockt. Kommentar korrigiert (kein Beschönigen). |
| Z2-5 | `lib/useModalA11y.ts:24` | leicht | Neue Sichtbar-Prüfung zählte ein `display:none`+`position:fixed`-Element als fokussierbar (offsetParent null, aber position fixed) → `.focus()` No-op könnte Tab-Umbruch stoppen. | **behoben** — bei fixed zusätzlich `display!=='none'` und `visibility!=='hidden'` verlangt. |

**Als KORREKT bestätigt (keine Änderung nötig, per Frage durchgespielt):** money-Rundung (positive Werte unverändert, Negative jetzt backend-gleich), berlinDay (DST-fest), parseOkBody, Fokus-in-Dialog (autoFocus-Guard greift), UnterschriftCanvas-ResizeObserver (kein Loop/Wipe), Email-Regex (keine Falsch-Ablehnungen), ListStates type=button, Letzter-Admin-Zähler (RLS-scoped, kein Miscount), client-errors (rate-limit greift, kein OOM, Prefix-Match sauber), DomainExceptionHandler-Reihenfolge, ALLE 17 geänderten Seiten (0 Regressionen), ALLE Deploy-Fixes (busybox `-quit`, root-schreibbares /state, rclone:1.68 real, smoke confirmName passt, 127.0.0.1-Bind bricht CI/dev nicht).

## Zyklus 2 — Frische-Augen-Tiefensweep über den UNVERÄNDERTEN Kern (2026-07-27)

Über die Re-Review der eigenen Runde-1-Fixes hinaus (Auftrag Zyklus 2: „alles erneut prüfen")
drei Subagenten mit frischen Augen auf die höchstwertige, in Runde 1 NICHT geänderte Fläche:
Geld-/Abrechnungslogik · Mandanten-Isolation auf Schreibwegen · Auth/RLS/Rate-Limit. Ergebnis:
4 echte Funde (1 kritisch, 1 hoch, 1 mittel, 1 leicht), alle behoben; Schreibwege-Isolation und
die gesamte Auth/RLS-Matrix (bis auf den CORS-Fund) als sauber **bestätigt**.

| ID | Ort | Schwere | Befund | Endzustand |
|---|---|---|---|---|
| Z2-6 | `Wm.Domain/Sales/Invoice.cs` (ReminderText.Build) · `InvoiceReminderService.cs:103` (SendDefaultAsync) · `frontend/lib/dunning.ts` + `pages/RechnungDetail.tsx` | **kritisch** | Der Mahn**brief**-Text forderte trotz Teilzahlung den vollen Bruttobetrag. `SendAsync` rechnete den offenen Betrag nur für Rückgabe/Schranke, baute den Body aber NICHT neu — der kommt fertig aus `SendDefaultAsync` (Sammel-Mahnung, `gross+fee`) bzw. vom Frontend (Einzel-Mahnung, `d.grossCents + nextFee`). 1.190 € Rechnung + 5 € Gebühr trotz 1.000 € Anzahlung ⇒ 1.195 € statt 195 € gemahnt. UI/Audit zeigten korrekt — nur der versendete Brief war falsch (im System unsichtbar). Der P-08-Kommentar behauptete die Behebung (Beschönigen). Bestätigt per Code. | **behoben** — `Build`/`defaultReminderEmail` nehmen jetzt `paidCents`, ziehen es sichtbar ab („Bereits gezahlt: −X") und mahnen den OFFENEN Rest (zentral via `OpenCents`). SendDefaultAsync lädt `PaidCents`. Neue Unit-Tests (.NET + Vitest) sperren den 1.190/1.000/195-Fall. Nebenbei: backend-Eurotext gruppiert jetzt Tausender („1.190,00 €", Designregel), deckungsgleich mit dem Frontend. |
| Z2-8 | `Wm.Api/Program.cs:302-306` (CORS-Policy „app") | **hoch** | `WithMethods("GET","POST","PUT","DELETE")` ohne **PATCH**. Die native App lädt von `https://localhost`/`capacitor://localhost` und ruft die API absolut (cross-origin) — der WebView erzwingt Preflight. Die beiden einzigen PATCH-Endpunkte sind offline-kritisch: `PATCH /assets/{id}` (Merge, ADR-0023) und `PATCH /protocols/{id}/items/{itemId}` (Autosave). Ohne PATCH scheitert der Preflight, die App-Kern-Feldabläufe brechen. Same-origin-Web (hinter Caddy) unberührt ⇒ in Web-Tests unsichtbar. Bestätigt. | **behoben** — „PATCH" in die App-CORS-Methoden aufgenommen (Kommentar erklärt warum). |
| Z2-7 | `Wm.Infrastructure/Repositories/InvoiceRepository.cs:200-204` (ForExportAsync) | mittel | Offen = `OpenCents(gross+fee, Paid)`, `Paid` = Summe der Zahlungsdatensätze. „Als bezahlt markieren" (`SetStatus` Issued→Paid) setzt nur `PaidOn`, legt KEINEN Zahlungsdatensatz an ⇒ `Paid=0`, Status=Bezahlt, Offen=voll. Dieselbe Export-Zeile behauptet „Bezahlt" UND voll offen — Scheinforderung für Steuerberater/OP-Liste. Bestätigt. | **behoben** — bei Status Storno **UND** Bezahlt ist Offen=0. Neuer Integrationstest (mark-paid ⇒ Offen 0,00). |
| Z2-9 | `Wm.Domain/Sales/ServiceContract.cs:108-109` (IndexedPriceCents) | leicht | `int + (int)(long…)` und Rück-Cast nach `int PriceCents`; bei jeder Auto-Verlängerung überschrieben und NICHT neu gegen die Eingabegrenze validiert. Bei extremem Index über mehrere Perioden Überlauf von `int.MaxValue` ⇒ negative Vertragsposition. Nur mit unrealistischen Eingaben. Unsicher/leicht. | **behoben** — durchgehend `long`, sättigend auf `int` begrenzt (kippt nie ins Negative). Unit-Test mit `int.MaxValue`-Eingabe. |

**Als KORREKT bestätigt (kein Fund, per Trace belegt):**
- **Schreibwege-Mandantenisolation (ganze Fläche):** jeder Endpunkt löst jede request-getragene Fremd-Id vor dem Schreiben org-auf (RLS-gescopeter EF-Query oder „gehört-zu"-Check) — vollständige DTO-Matrix geprüft (BulkAssign/Schedule/Reschedule TechnicianId+TaskIds, Quote CustomerId/DefectIds, Contract SetAssets, Invoice CustomerId/SourceQuote/SourceMaterial, Asset RoomId/CategoryId, Protocol/Material/Plan/Payment). Kein Existenz-Orakel (fremd vs. nicht-existent ⇒ gleicher Code).
- **Auth/RLS/Rate-Limit:** RLS-Policy-Matrix je Mandanten-Tabelle (ENABLE+FORCE, USING+WITH CHECK) über Migrationen 001–056; GUC `set_config(...,true)` durchgehend transaktionslokal, fail-closed ohne Kontext; Rate-Limit-Kette (IP zuerst) deckelt attacker-kontrollierte Partitionen; Token-Rotation mit Einmal-Widerruf + Diebstahl-Signal; JWT-Claims ausschließlich serverseitig; Policy je Mutations-Endpunkt konsistent mit ADR-0014. Kein weiterer Fund.
- **Geld (Rest):** kaufmännische Rundung (backend/Frontend deckungsgleich, Steuer auf Summenebene), Teilzahlungs-Verrechnung/Reconcile (Paid→Issued bei Zahlungslöschung), driftfreie Vertragsperioden + DB-Unique gegen Doppelabrechnung.

## Zyklus 3 — Schluss-Regression + „Fehler kommen in Familien" (2026-07-27)

Für jeden Z2-Fund gezielt nach Geschwistern derselben Fehlerklasse gesucht (ein Subagent,
Familie A = kundenseitiger Geldtext aus Brutto ohne Teilzahlung · Familie B = Offen-Betrag ohne
Berücksichtigung des Paid-STATUS). Ein echtes Geschwister gefunden und behoben.

| ID | Ort | Schwere | Befund | Endzustand |
|---|---|---|---|---|
| Z3-1 | `Wm.Infrastructure/Repositories/InvoiceRepository.cs:326` (GetAsync → InvoiceDetail.OpenCents) | mittel | **Geschwister von Z2-7 (Familie B).** Die Detailansicht rechnete `OpenCents(total, paid)` OHNE Status-Guard — anders als die bereits gepatchten `ForExportAsync`/`ByCustomerAsync`. Eine per „als bezahlt markieren" (Issued→Paid, kein Zahlungsdatensatz ⇒ paid=0) gesetzte Rechnung zeigte in der Detailansicht „Offen: <voll>" in Rot, bot trotz Status „Bezahlt" erneut die Zahlungserfassung an, und der falsche Wert floss in die Audit-Logs. Bestätigt (die Inkonsistenz zwischen gepatchten und ungepatchtem Aufrufer war der Beweis). | **behoben** — gleicher Guard (`Status is Storno or Bezahlt ⇒ Offen=0`). Integrationstest ergänzt (Detail nach mark-paid ⇒ offen 0). |

**Familie A (kundenseitiger Geldtext): kein weiteres Geschwister** — geprüft und sauber: Rechnungs-PDF
(zeigt bewusst den vollen Rechnungsbetrag, ist das Original-Dokument, trägt keine Zahlungsdaten),
Rechnungs-E-Mail (nennt keinen Betrag), WeeklyDigest (intern, kein Geld), Kundenportal (nur
Terminverschiebung, keine Rechnungsanzeige), OffenePosten/Reports (Büro-only, Issued-gefiltert).
**Familie B (Offen-Betrag ohne Paid-Status): außer Z3-1 sauber** — `OpenItemsAsync`/`ReportsRepository`
sind auf `Status==Issued` vorgefiltert (paid-markierte Rechnungen fallen raus), `ByCustomerAsync`/
`ForExportAsync` tragen den Guard, `Reconcile` kippt bei Unterdeckung korrekt Paid→Issued zurück.

**Schluss-Regression (Zyklus 3, nach Z3-1):** SQL-Suite (9) grün · .NET Unit 290 · .NET Integration
**348/348** (inkl. Z2-7-/Z3-1-Tests) · tsc 0 · Vitest 256. Kein Test aufgeweicht/übersprungen.
Ehrlichkeitsnotiz (Anti-Beschönigen): Ein erster voller Integrationslauf zeigte 134 Fehlschläge —
Ursache war KEIN Codefehler, sondern eine selbstverschuldete Test-Kollision: die SQL-Suite
(`run_tests.sh`) macht `DROP DATABASE wartungsmanager WITH (FORCE)`, und die Integrationstests nutzen
laut `PostgresFixture` (Migration 002 verdrahtet den Namen hart) DIESELBE DB — parallel gestartet zog
der Drop den laufenden Tests die Verbindungen weg. Der isolierte Wiederholungslauf war 348/348 grün.
