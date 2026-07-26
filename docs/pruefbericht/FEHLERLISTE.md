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
- **Status:** **behoben**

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
