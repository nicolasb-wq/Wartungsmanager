# ZWEITPRÜFUNG — zweiter Volldurchlauf & Release-Reife

Branch: `release/plattform-final` · Ausgangsstand `08e02b1` (= `master` nach der Tiefenprüfung).

Konfidenz-Marker wie in der Erstprüfung:
**Bestätigt** = durch Test/Repro belegt · **Glaube ich** = Code gelesen, noch nicht ausgeführt ·
**Unsicher** = Indiz, Gegenprüfung nötig · **Weiß ich nicht** = offen.

> **Arbeitsstand:** Etappen 0–6 sind abgeschlossen. Die Kurzfassung mit den drei Listen
> (FERTIG mit Beleg · RESTLISTE · MAC-LISTE) steht in `RELEASE-STATUS.md`; die Testnachweise in
> `TESTPROTOKOLL.md`; die Punkte, die nur auf echter Hardware gehen, in `GERAETE-CHECKLISTE.md`.

---

## Etappe 0 — CI reparieren (abgeschlossen)

Ausgangslage: `CI / integration-tests` rot, 7 fehlgeschlagen / 285 bestanden.

Alle sieben Fehlschläge hatten **eine** Ursache, und sie war ein echter Robustheitsdefekt, kein
Testproblem: Auf dem GitHub-Runner gibt es kein Chromium. Die PDF-Erzeugung scheiterte daher, und
zwar auf zwei Weisen, die beide falsch waren:

1. Der Fehler kam als nacktes **500 „Interner Fehler"** heraus, ohne Detail — für das Büro nicht von
   einem Programmfehler zu unterscheiden.
2. Im **Sammel-Mahnlauf** riss die erste Ausnahme den kompletten Lauf ab. Die restlichen
   überfälligen Rechnungen wurden stillschweigend nicht gemahnt.

Behoben an der Ursache: `PdfRendererUnavailableException` → **503** mit Erklärung, und der
Sammellauf sichert jede Rechnung einzeln ab. Die CI-Abdeckung wurde dabei **erhöht**, nicht
gesenkt: drei neue Tests laufen immer, und ein Ersatz-Renderer lässt die Geldlogik (Mahnstufen,
Gebühren, offene Posten) auch ohne Browser durchlaufen. Kein Test wurde gelöscht, übersprungen
oder abgeschwächt.

Ergebnis: alle fünf CI-Jobs grün, Build ohne Warnungen, 295 Integrations- + 275 Unit-Tests grün
mit und ohne Chromium.

---

## Etappe 1 — zweiter Funktionsdurchlauf

### Was gezielt angegriffen wurde

Die Erstprüfung hatte die **Lesewege** abgeklopft (fremde Id im Pfad ⇒ 404, Listen/Exporte strikt
org-gescopet) und dabei keine Lücke gefunden. Für diesen Durchlauf habe ich die andere Richtung
gewählt: **die Schreibwege.** Die Frage war nicht „kann A die Daten von B sehen", sondern
„kann A eine Zeile anlegen, die auf eine Zeile von B ZEIGT".

Der Grund für diese Frage steht im Schema: **kein einzelner der 60 Fremdschlüssel ist
zusammengesetzt** — es gibt nirgends `FOREIGN KEY (organization_id, …)`. Und PostgreSQL prüft
Fremdschlüssel als Tabellen-Eigentümer, also **unter Umgehung von RLS**. Die Mandantengrenze auf
Schreibwegen hängt damit ausschließlich daran, dass jeder Endpunkt jede aus dem Request stammende
Fremd-Id vorher gegen die eigene Org auflöst. An drei Stellen tat er das nicht.

### A — Kritisch

#### Z-01 · Fremd-Ids aus dem Request-Rumpf wurden ungeprüft als Fremdschlüssel geschrieben
- **Stellen:** `Wm.Infrastructure/Repositories/AssetsRepository.cs` (`CreateAssetAsync`,
  `UpdateAssetAsync`, `UpdateAssetMergeAsync`), `Wm.Infrastructure/Repositories/InvoiceRepository.cs`
  (`UpdateDraftAsync`), `Wm.Api/Common/DomainExceptionHandler.cs`
- **Befund (Bestätigt, per Test belegt):** Vier Angriffe kamen durch:
  - `POST /properties/{eigen}/assets` mit `roomId` von Betrieb B ⇒ **201**. Die Anlage in A verwies
    auf einen Raum in B.
  - `PUT /assets/{eigen}` mit fremder `roomId` ⇒ **200**, gleiches Ergebnis über den Änderungsweg.
  - `PUT /invoices/{eigen}` mit fremder `sourceMaterialId` ⇒ **200**. Die Rechnungsposition in A
    verwies auf einen Artikel in B.
  - Eine **erfundene** `roomId` ⇒ **500**. Damit war der Statuscode zugleich ein
    **Existenz-Orakel**: 500 heißt „gibt es nirgends", 201 heißt „gibt es bei einem anderen
    Betrieb". Wer raten will, kann fremde Bestände so abtasten, ohne eine einzige Zeile zu lesen.
- **Auswirkung:** Kein Datenleck im Lesepfad (die EF-Filter und RLS halten dort), aber ein Bruch der
  Mandanten-Integrität: Zeilen, die über die Betriebsgrenze zeigen. Solche Verweise sind später
  weder sauber löschbar (FK `RESTRICT`) noch sinnvoll anzeigbar, und beim Stellen einer Rechnung
  behauptet die Position einen Materialverbrauch, der keinem Artikel zugeht. Dazu das Orakel.
- **Korrektur:** `roomId` wird gegen das **Ziel-Objekt** aufgelöst (strenger als „gleiche Org" und
  fachlich richtig — ein Raum eines anderen Gebäudes ist auch innerhalb des Betriebs falsch),
  `categoryId` gegen den sichtbaren Katalog (System-Einträge oder eigene), `sourceMaterialId` gegen
  die eigenen Artikel. Alle drei melden **422 mit Feldnamen**. Der Offline-Merge-Weg (PATCH) prüft
  ebenfalls, aber nur die Felder, die er wirklich ändert — ein Patch ohne `roomId` darf nicht am
  unveränderten Bestand scheitern.
  Als Netz mappt der Exception-Handler jetzt `23503` (Fremdschlüsselverletzung) auf **422**, und
  zwar **ohne** Nennung von Tabelle oder Constraint: eine 23503 unterscheidet „gibt es nirgends"
  nicht von „gibt es bei einem anderen", also darf die Antwort das auch nicht.
- **Nachweis:** `backend/tests/Wm.IntegrationTests/Api/MandantenAngriffTests.cs` — 21 Angriffe über
  alle Schreibwege (Kunde, Objekt, Raum, Anlage, Plan, Material, Rechnung, Zahlung, Vertrag,
  Vertragsabdeckung, Techniker-Zuweisung, Terminierung, Passwort, Nachricht) plus die Gegenprobe
  „erfundene Id ⇒ Eingabefehler, kein Serverfehler" und „Nummernkreise laufen je Betrieb getrennt".
  Vor der Korrektur 4 rot, danach 21 grün.
- **Status:** behoben

#### Z-02 · Ohne SMTP behauptete das System Versand — samt gebuchter Mahngebühr
- **Stellen:** `Wm.Infrastructure/Mail/MailTransport.cs`, `Wm.Api/Program.cs`,
  `Wm.Infrastructure/Mail/DocumentMailService.cs`, `deploy/preflight.sh`
- **Befund (Bestätigt):** Ist `Mail:Host` leer, greift `LoggingMailTransport`: er schreibt die Mail
  ins Log und gibt `Task.CompletedTask` zurück. Die ganze Kette darüber verbucht das als Erfolg.
  Bei der Mahnung heißt das: Mahnstufe eskaliert, **Mahngebühr gebucht**, `LastRemindedOn` gesetzt,
  Protokoll sagt „1. Mahnung verschickt an kunde@…", API antwortet 200 — für ein Schreiben, das nie
  existierte. Ein Kunde trüge eine Gebühr für nichts, und das Protokoll behauptete eine Zustellung.
  In `compose.prod.yml` steht `Mail__Host: ${WM_MAIL_HOST:-}` — **leer ist der Default**, der
  Zustand war also der Normalfall eines frischen Deployments. `preflight.sh` meldete ihn zudem
  ausdrücklich als „✓ Mail ohne Host → Logging-Fallback".
- **Korrektur:** Außerhalb der Entwicklung bricht die API den Start ab, wenn `Mail:Host` oder die
  Absenderadresse fehlt — dieselbe Haltung wie beim Migrator-Guard aus der Erstprüfung: ein lauter
  Startfehler ist besser als ein System, das scheinbar läuft. `preflight.sh` meldet beides jetzt
  rot. Wo der Fallback erlaubt bleibt (Entwicklung, Tests, E2E), trägt der Protokolleintrag den
  Vermerk „nur protokolliert — kein SMTP konfiguriert", und der Mahnpfad protokolliert eine
  Warnung, dass Stufe und Gebühr ohne Versand fortgeschrieben wurden.
- **Nachweis:** `MailAusfallTests.Ohne_echten_Versand_vermerkt_das_Protokoll_dass_nur_geloggt_wurde`
  plus Gegenprobe `Echter_Versand_traegt_keinen_Nur_protokolliert_Vermerk`.
- **Status:** behoben
- **Ehrliche Einordnung:** Der Startabbruch macht den Produktionsfall unmöglich, statt die
  Fachlogik umzubauen. Das ist bewusst die kleinere Änderung: Mahnstufe und Gebühr im
  Entwicklungsmodus anders zu behandeln als in Produktion hätte zwei Verhaltensweisen derselben
  Geldlogik bedeutet — genau die Art Sonderfall, die später jemand übersieht.

### B — Hoch

#### Z-03 · Sammel-Mahnung meldete grünen Erfolg, obwohl keine einzige Mahnung rausging
- **Stellen:** `Wm.Api/Sales/InvoiceEndpoints.cs`, `frontend/src/pages/OffenePosten.tsx`
- **Befund (Bestätigt, per Test belegt):** **Das ist eine Regression meines eigenen
  Etappe-0-Fixes.** Seit der Sammellauf pro Rechnung abfängt, endet ein Totalausfall (Renderer oder
  SMTP weg) nicht mehr in einem 500, sondern in **HTTP 200** mit `{total: 12, sent: 0, failed: 12}`.
  Das Feld `failed` stand aber weder im Protokolltext noch in der Oberfläche — dort erschien ein
  grün umrandeter Kasten mit `role="status"`: „Sammel-Mahnung: 0 von 12 verschickt." Aus einem
  lauten Fehler war ein Erfolgskasten geworden. ADR-0075 nennt `failed` ausdrücklich als Teil der
  Zusammenfassung; die Umsetzung war an beiden Stellen schuldig geblieben.
- **Korrektur:** `failed` steht im Protokolltext und im Banner. Ging **keine** Mahnung raus, obwohl
  Fehler auftraten, ist es kein Erfolg, sondern eine Warnung (`role="alert"`, Warnfarbe).
- **Nachweis:** `MailAusfallTests.Sammel_Mahnung_meldet_Fehlschlaege_statt_stiller_Null`.
- **Status:** behoben

#### Z-04 · Mailserver-Ausfall kam als nacktes 500, ohne Timeout
- **Stellen:** `Wm.Infrastructure/Mail/MailTransport.cs`, `Wm.Api/Common/DomainExceptionHandler.cs`
- **Befund (Bestätigt, per Test belegt):** Die Zwillings-Abhängigkeit des PDF-Renderers im selben
  Codepfad — und sie hatte die Behandlung nicht bekommen, die der Renderer in Etappe 0 erhielt.
  MailKit-Ausnahmen (Verbindung, Anmeldung, abgelehnter Empfänger) fielen bis zum Sammelfall
  „Interner Fehler" durch, ohne Detail. Betroffen: jeder Belegversand und jede Mahnung. Zusätzlich
  war **kein Timeout** gesetzt — ein geblockter SMTP-Port hängt die Anfrage bis zum TCP-Timeout, im
  Sammellauf je Rechnung erneut.
- **Korrektur:** `MailUnavailableException` → **503** mit Erklärung; 20-Sekunden-Timeout auf dem
  SMTP-Client. Der Mahnstand bleibt bei Ausfall unberührt (Stufe 0, Gebühr 0, kein Mahndatum) und
  ist damit erneut versuchbar — das war schon vorher richtig gebaut, ist jetzt aber auch belegt.
- **Nachweis:** `MailAusfallTests` (Belegversand ⇒ 503; Mahnung ⇒ 503 **und** Mahnstand unberührt).
- **Status:** behoben

#### Z-05 · Eine kaputte Kundenadresse blockierte jede Nacht alle Erinnerungen dahinter
- **Stelle:** `Wm.Domain/Messaging/Application/ReminderServices.cs`
- **Befund (Bestätigt, per Test belegt):** Der Sendelauf hatte keine Isolation pro Element. Eine
  einzige Ausnahme — typischerweise ein Tippfehler in einer Kunden-Mail, den der Server mit
  „Empfänger abgelehnt" quittiert — riss den ganzen Batch ab. Alles dahinter blieb `queued`, und
  weil die Reihenfolge stabil ist, blockierte dieselbe kaputte Adresse **jede Nacht erneut** alles
  hinter sich. Über `/jobs/run-reminders` bekam der Admin einen 500 ohne Zähler, obwohl ein Teil
  real draußen war.
- **Korrektur:** Isolation pro Erinnerung; die betroffene bleibt `queued` und wird beim nächsten
  Lauf erneut versucht. Gegenstück gegen den Totalausfall: nach fünf Fehlern hintereinander bricht
  der Lauf ab, statt 40 × in den SMTP-Timeout zu laufen. `failed` steht im Report, im Protokoll, in
  der API-Antwort und in der Oberfläche.
- **Nachweis:** zwei Unit-Tests in `Wm.Tests/ReminderServiceTests.cs` (eine abgelehnte Adresse
  blockiert die übrigen nicht; bei dauerhaftem Ausfall Abbruch nach fünf Fehlern).
- **Status:** behoben

#### Z-06 · Ein kaputter Wartungsplan konnte einem Betrieb dauerhaft alle Aufgaben nehmen
- **Stelle:** `Wm.Infrastructure/Jobs/MaintenanceJobs.cs`
- **Befund (Bestätigt, per Code-Lesung belegt):** `GenerateAllAsync` lief `foreach` über alle
  aktiven Pläne **ohne** `try/catch` pro Plan, obwohl `ForEachOrg` die Isolation je Org direkt
  darüber vorbildlich macht. Ein einzelner Fehler (etwa: der Plan verschwindet zwischen Aufzählung
  und Zugriff) stoppte die Erzeugung für **alle folgenden Pläne derselben Org**. Bei einem dauerhaft
  scheiternden Plan entstanden für den ganzen Betrieb **nie wieder** Wartungsaufgaben — jede Nacht
  neu, sichtbar nur als eine Zeile im Containerlog.
- **Auswirkung:** Bei gesetzlich vorgeschriebenen Wartungen der teuerste stille Ausfall im System:
  fällige Wartungen erscheinen einfach nicht, und niemand vermisst, was nie aufgetaucht ist.
- **Korrektur:** Isolation pro Plan mit Fehlerprotokollierung und Zähler.
- **Status:** behoben
- **Ehrliche Einordnung:** Kein Test. Die Fehlersituation (Plan verschwindet mitten im Job) ist auf
  dieser Ebene nur mit erheblichem Aufwand herzustellen; die Isolation entspricht wörtlich dem
  Muster, das `ForEachOrg` und `ContractBillingService.RunDueAsync` im selben Repo bereits
  verwenden und das dort getestet ist. **Glaube ich** (kein Repro) — bewusst so ausgewiesen.

### C — Mittel

#### Z-07 · CSV-Import warf 500 bei einer leeren Datei, und die Oberfläche schwieg
- **Stellen:** `Wm.Api/Crm/CsvEndpoints.cs`, `frontend/src/pages/Kunden.tsx`,
  `frontend/src/pages/Auswertungen.tsx`
- **Befund (Bestätigt):** `CsvReader.Parse` wirft `InvalidDataException` („Die Datei enthält keine
  Datenzeilen."), gefangen wurde nur `ArgumentException` — reine Nutzereingabe kam also als
  **500** zurück. Dazu die Frontend-Hälfte: Import und **beide** CSV-Exporte hatten keinen
  Fehlerzweig (`try/finally` ohne `catch`). Der Knopf sprang zurück, `onSettled` leerte das
  Datei-Feld, keine Meldung — der Nutzer wählte dieselbe Datei erneut und bekam wieder nichts.
- **Korrektur:** 422 statt 500; Fehleranzeige mit `role="alert"` für Import und beide Exporte.
- **Status:** behoben

#### Z-08 · Der Protokoll-Abschluss beim Kunden scheiterte lautlos
- **Stelle:** `frontend/src/pages/Protokoll.tsx`
- **Befund (Bestätigt):** Nur echte Netzfehler gehen in die Outbox; 422 („Protokoll unvollständig",
  eine Position ohne Ergebnis) und 409 („schon abgeschlossen") warfen durch — ohne `isError`-Zweig.
  Beim Tippen auf „Abschließen & einfrieren" passierte **nichts**: Dialog blieb stehen, Knopf wurde
  wieder aktiv.
- **Auswirkung:** Das ist die zentrale Handlung der Technikerarbeit, ausgeführt beim Kunden vor Ort.
  Er versucht es erneut, gibt auf, fährt weg — die Wartung gilt als nicht abgeschlossen.
- **Korrektur:** Fehleranzeige mit der Servermeldung.
- **Status:** behoben

#### Z-09 · Scheiternde Verschlüsselung ließ einen Klartext-Dump der Kundendatenbank liegen
- **Stellen:** `deploy/backup.sh`, `deploy/backup-crypt-drill.sh`
- **Befund (Bestätigt, per Drill belegt):** Die Reihenfolge war falsch: der Klartext-Dump wurde
  **zuerst** auf den endgültigen Namen umbenannt und **danach** verschlüsselt. Scheiterte die
  Verschlüsselung, blieb der vollständige Klartext liegen — unter einem Namen, den `restore.sh
  latest` akzeptiert und den der Off-Site-Spiegel in den Bucket geschoben hätte. Genau das, was die
  Verschlüsselung verhindern soll. Realistischer Auslöser: die age-Empfängerdatei fehlt, und Docker
  legt für den Bind-Mount stillschweigend ein **leeres Verzeichnis** an.
- **Korrektur:** erst verschlüsseln, dann final benennen. Der finale Name existiert erst, wenn der
  Inhalt seine endgültige Form hat.
- **Nachweis:** neuer Drill-Schritt 4b (Verzeichnis als Empfängerdatei ⇒ Exit ≠ 0, kein
  Klartext-Dump, keine halbe Datei, Backup-Verzeichnis unverändert).
- **Selbstkorrektur:** Dieser Prüfschritt hat im ersten Anlauf **meine eigene Reparatur** widerlegt:
  bei Fehlschlag liefert die Kommandosubstitution einen leeren String, mein `rm -f "$tmp"` löschte
  also nichts, und die Klartext-`*.partial` blieb liegen. Erst der zweite Anlauf ist grün. Ohne den
  Prüfschritt hätte ich den Fix für fertig gehalten.
- **Status:** behoben

#### Z-10 · Der empfohlene Off-Site-Spiegel übertrug die verschlüsselten Backups nicht
- **Stelle:** `deploy/offsite-sync.sh`
- **Befund (Bestätigt, per Code-Lesung belegt):** Der Filter kannte nur
  `wartungsmanager-*.sql.gz`. Mit age-Verschlüsselung — der in `.env.example` **empfohlenen**
  Konfiguration — heißen die Dumps `*.sql.gz.age` und matchten nicht. Mit dem Default
  `OFFSITE_MODE=sync` löschte rclone zusätzlich früher gespiegelte Dumps im Bucket als „überzählig".
  Das WAL-Set wurde ungefiltert korrekt gespiegelt, was den Eindruck „läuft" verstärkte, und die
  Ausgabe blieb „✅ Off-Site-Spiegel aktuell", Exit 0.
- **Auswirkung:** Die empfohlene Konfiguration hatte **keine** Off-Site-Kopie der Datenbank, ohne
  dass irgendetwas darauf hinwies. Ein Serverausfall hätte Daten und Backup gleichzeitig getroffen.
- **Korrektur:** Filter ergänzt, plus **Gegenzählung** nach dem Lauf: liegen lokal Dumps und im Ziel
  keine, ist der Lauf rot. Ein Filter, der nichts trifft, ist sonst von einem erfolgreichen Lauf
  nicht zu unterscheiden — genau daran blieb der Fehler unbemerkt.
- **Status:** behoben (die Gegenzählung selbst ist ungetestet — kein rclone-Ziel in dieser Umgebung:
  **Glaube ich**)

#### Z-11 · Ein dauerhaft scheiterndes Backup sah aus wie ein funktionierendes
- **Stellen:** `deploy/backup.sh`, `deploy/compose.prod.yml`
- **Befund (Bestätigt, per Code-Lesung belegt):** `dump_once || echo "…"` in einer `while true`-
  Schleife, `restart: unless-stopped`, **kein Healthcheck**. Der Betreiber sah `backup   Up 3
  months` — grün. Nach `BACKUP_KEEP_DAYS` hatte die Rotation zusätzlich die letzten **guten** Dumps
  entfernt: dann existierte kein Backup mehr, und nichts hatte es gemeldet.
- **Korrektur:** jeder erfolgreiche Dump schreibt einen Zeitstempel; ein Healthcheck wird rot,
  sobald dieser älter als 36 Stunden ist (täglicher Lauf ⇒ ein ausgefallener Lauf ist sichtbar).
- **Status:** behoben

#### Z-13 · Geänderte Migration wurde stillschweigend nie angewandt
- **Stelle:** `deploy/migrate.sh`
- **Befund (Bestätigt, per Code-Lesung belegt):** Checksummen-Abweichung war nur eine **Warnung**
  mit `continue` und Exit 0. Eine nachträglich geänderte Migration wird damit nie angewandt, der
  Migrations-Dienst meldet Erfolg, und die API startet gegen ein Schema, das nicht zum Code passt.
  Inkonsistent war es zudem: doppelte Nummern brechen im selben Skript hart ab.
- **Korrektur:** harter Abbruch mit beiden Checksummen im Klartext und dem Hinweis, dass Migrationen
  append-only sind. Escape-Luke `MIGRATE_ALLOW_CHECKSUM_DRIFT=1` für den Fall einer nachweislich
  harmlosen Abweichung — mit dem ausdrücklichen Hinweis, dass die Datei dann weiterhin unangewandt
  bleibt.
- **Status:** behoben

#### Z-14 · Fehlender Browser ließ das Deployment grün aussehen
- **Stelle:** `deploy/api-entrypoint.sh`
- **Befund (Bestätigt, per Code-Lesung belegt):** `set -e` greift in einer Pipeline nur auf den
  letzten Befehl, und `ls` schrieb seinen Fehler nach `/dev/null` — ein fehlender Browser war
  unsichtbar. Es blieb bei einer WARN-Zeile, der Container startete, und der Healthcheck prüft nur
  `/health/ready` (Datenbank). Das Deployment war grün, die PDF-Erzeugung kaputt.
- **Auswirkung:** **Jedes** Dokument dieses Produkts hängt am Renderer: Angebot, Rechnung,
  Wartungsprotokoll, Mahnung mit Anhang, DSGVO-Auskunft. Gemerkt hätte es der Betrieb erst, als
  jemand ein PDF braucht — im Kundengespräch.
- **Korrektur:** lauter Startabbruch. Das Image **bringt** Chromium mit; ist der Pfad nicht
  auflösbar, ist das Image oder die Konfiguration defekt und keine Laufzeitschwankung. Ein
  abweichender Pfad lässt sich per `Pdf__ChromiumPath` vorgeben.
- **Status:** behoben
- **Abgewogen:** Readiness-Probe um Chromium erweitern wäre falsch — das nähme die ganze API aus
  der Rotation für einen Defekt, der nur Dokumente betrifft. Der Startabbruch trifft die
  Einmal-Entscheidung „ist dieses Image lieferfähig", nicht den Dauerbetrieb.

### D — Niedrig (Anzeige-Wahrheit)

| Nr. | Stelle | Befund | Status |
|---|---|---|---|
| Z-12 | `frontend/src/pages/Heute.tsx` | Der Vorwärm-Effekt für Checklisten hing an einem Array, das bei **jedem** Render neu entstand — er feuerte nach jedem Render erneut und stieß für jede sichtbare Aufgabe einen weiteren Abruf an. Auf einem Tagesplan mit zehn Aufgaben zehn Anfragen pro Render, dauerhaft im Hintergrund: unnötige Last auf Mobilfunk (Datenvolumen, Akku) und Server. Jetzt memoisiert, Abhängigkeit sind die IDs als String. | behoben |
| Z-15 | `RechnungDetail.tsx`, `AngebotDetail.tsx`, `VertragDetail.tsx` | `catch { setPdfError(true) }` warf die gute Servermeldung weg und ersetzte sie durch „Bitte erneut versuchen". Bei fehlendem Browser (503 „PDF-Erzeugung nicht verfügbar") ist dieser Rat sachlich falsch — erneut versuchen hilft nicht. Jetzt trägt die Anzeige den echten Grund. | behoben |
| Z-16 | `components/ZahlungenSektion.tsx` | Nur der Buchungsfehler war gerendert. Scheiterte das **Entfernen** einer Zahlung (409 aus dem Freeze-Trigger), verschwand die Meldung ersatzlos: die Zahlung blieb in der Liste, ohne Erklärung. Bei Geldbuchungen die Stelle, an der man dem Bildschirm glauben können muss. | behoben, Vitest-Nachweis (rot ohne Fix) |
| Z-17 | `pages/VertragDetail.tsx` | `find(Boolean)` über drei Fehlerobjekte nahm immer den ersten gesetzten. React Query behält `error` aber bis zum nächsten Erfolg **dieser** Mutation — ein alter „Aktivieren"-Fehler überdeckte damit dauerhaft jeden späteren Fehler von „Jetzt abrechnen" oder „Kündigen". Der Nutzer las eine Meldung, die zu seiner Aktion nicht gehörte. Jetzt gewinnt die zuletzt angestoßene Mutation. | behoben |

---

## Was gezielt angegriffen wurde und HIELT

Diese Liste gehört dazu: ein Angriff, der nichts findet, ist ein Ergebnis.

- **17 von 21 Angriffen** in `MandantenAngriffTests` waren von Anfang an abgewehrt: Rechnung,
  Angebot und Vertrag auf einen fremden Kunden (jeweils 422), Rechnung aus fremdem Angebot (404),
  Objekt unter fremdem Kunden, Raum und Anlage unter fremdem Objekt, Wartungsplan für fremde
  Anlage, Bestandsbewegung auf fremdes Material, Zahlung auf fremde Rechnung, Vertragsabdeckung mit
  fremder Anlage, fremden Vertrag abrechnen, Zuweisung und Terminierung auf einen fremden
  Techniker, Passwort eines fremden Benutzers setzen, Nachricht an einen fremden Techniker.
- **Nummernkreise** laufen je Betrieb getrennt: zwei Betriebe stellen je ihre erste Rechnung und
  bekommen beide die Nummer 1. Ein gemeinsamer Zähler wäre ein Informationsleck über das
  Geschäftsvolumen anderer Betriebe und eine Lücke im eigenen Nummernkreis (GoBD).
- **Bulk-Operationen** über `ExecuteUpdateAsync`/`ExecuteDeleteAsync` (36 Stellen geprüft) bleiben
  im Org-Scope: alle betroffenen Entities sind `ITenantEntity`, der globale Query-Filter greift also
  auch dort, und RLS liegt darunter.
- **Roh-SQL-Inserts** (4 Stellen: Aufgaben-Generierung, ICS-Feed, Umterminierung, Notifications)
  setzen `organization_id` ausdrücklich aus dem Tenant-Kontext — der SaveChanges-Interceptor greift
  bei Roh-SQL nicht, und das ist an jeder Stelle sauber kommentiert.
- Die **Erstprüfungs-Korrekturen** wurden stichprobenweise gegengeprüft: Zeitzonen-Tagesgrenze,
  Passwort-Reset samt Session-Widerruf, Vertrags-Doppelabrechnung, Kunden-Export-Rechte,
  PDF-Nichtverfügbarkeit — alle weiterhin grün, keine Regression.

---

## Offen aus der Erstprüfung

- **Z-5 (Erstprüfung):** Ablauf + Widerruf für den Verschiebe-Token. Entscheidung steht
  („umsetzen mit Übergangsfrist, beide Formate akzeptieren"), noch nicht umgesetzt.
- **Zwei Punkte, die kein Code lösen kann:** ein zweites Admin-Konto anlegen (ohne Admin gibt es
  keine Passwort-Wiederherstellung), und die Backup-/Restore-/PITR-Übungen selbst fahren. Der
  Restore- und der Verschlüsselungs-Drill sind in dieser Etappe **echt gelaufen** und grün; der
  PITR-Drill steht noch aus.

---

## Etappe 2 — Design- und Gerätecheck

### Methode, ehrlich getrennt

| Was | Wie geprüft |
|---|---|
| Navigation, Überlauf, Touch-Ziele | **automatisiert gemessen** im echten Chromium, 5 Formate × beide Ausrichtungen (`geraete-zustaende-e2e.mjs`) |
| Vier Zustände je Ansicht | **Code-Analyse aller 24 Seiten** + automatisierter Nachweis für die drei kritischsten |
| Barrierefreiheit | axe-core (bestand schon vorher), hell und dunkel |
| Kamera, Finger-Unterschrift, Sonnenlicht, Handschuhe, Systemschriftgröße, schwaches Netz, Drucken | **nicht geprüft** — Hardware/Umgebung. Steht in `GERAETE-CHECKLISTE.md` |

### A — Kritisch

#### Z-18 · Ein Ladefehler wurde als „nichts zu tun" ausgegeben
- **Stellen:** `pages/Heute.tsx`, `pages/Aufgaben.tsx`, `pages/Plan.tsx`, `pages/Verkaufschancen.tsx`
- **Befund (Bestätigt, per Browser-Test belegt):** Vier datenladende Ansichten lasen nur `data` und
  fielen auf `?? []` zurück — es gab **weder Lade- noch Fehlerzustand**. Ein gescheiterter Abruf war
  damit von „keine Daten" nicht zu unterscheiden:
  - `Heute` (Technikerseite): „**Keine zugewiesenen Aufgaben. 🎉**"
  - `Aufgaben` (Dispo): „Keine Aufgaben für diese Filter."
  - `Plan`: „Keine Termine in dieser Woche."
  - `Verkaufschancen`: „Noch keine Mängel erfasst."
- **Auswirkung:** Auf der Technikerseite die schädlichste Verwechslung im ganzen System — der
  Monteur liest „alles erledigt" und fährt heim, obwohl Wartungen offen sind. In der Dispo führt es
  zu Doppelvergabe von Terminen, bei den Verkaufschancen verschwinden offene Angebote so, dass
  niemand sie vermisst. Die eigene Design-Regel sagt dazu wörtlich: „Jede Liste und jede
  datenladende Ansicht braucht vier Zustände. Fehlt einer = nicht fertig."
  Bemerkenswert: der Read-Cache dokumentiert die Absicht seit Langem („die UI zeigt „offline, noch
  nie geladen""), nur hatte sie niemand umgesetzt.
- **Korrektur:** Lade- und Fehlerzustand über die gemeinsamen Komponenten (`ListSkeleton`,
  `LoadError` mit „Erneut versuchen") — also gleiche Sprache wie die sechs Listen, die es richtig
  machten. Bei `Heute`/`Aufgaben` unterscheidet die Meldung zusätzlich „offline und noch nie
  geladen" von „Abruf fehlgeschlagen", weil der Read-Cache genau dann wirft. `Aufgaben` trennt jetzt
  auch die beiden Leerfälle (gar keine Daten vs. keine Treffer für die Filter).
- **Nachweis:** `geraete-zustaende-e2e.mjs` bricht die API-Antwort im Browser ab und prüft, dass der
  Fehlerzustand erscheint, „Erneut versuchen" da ist und der jeweilige Leer-Satz **nicht**.
- **Beim Testschreiben gelernt:** Der Fehlerzustand greift nur beim **ersten** Laden. React Query
  behält bei einem gescheiterten Refetch die vorhandenen Daten und bleibt auf `status: 'success'` —
  die Liste zeigt dann den letzten Stand statt eines Fehlers. Das ist als Verhalten vertretbar
  (Daten sind besser als eine Fehlerseite), aber der Nutzer erfährt nicht, dass er Veraltetes sieht.
  **Bewusst zurückgestellt**, nicht vergessen: ein „Stand von …"-Hinweis wäre die richtige Lösung,
  gehört aber nicht in einen Fehlerzustand-Fix.
- **Status:** behoben

### B — Hoch

#### Z-20 · Auf Tablet-Hochformat und Handy-Querformat scrollte die ganze Seite seitwärts
- **Stelle:** `App.tsx` (Shell-Grid)
- **Befund (Bestätigt, gemessen):** `md:grid-cols-[13rem_1fr]` — ein `1fr`-Track hat implizit
  `min-width: auto` und wächst bis zur min-content-Breite seines Inhalts. Auf der breiten
  Aufgaben-Tabelle schob das das Layout über den Viewport: **Tablet hochkant (820 px) 184 px
  Überlauf, Handy quer (844 px) 160 px**. Die `overflow-x-auto`-Container der Tabellen waren korrekt
  gesetzt, konnten aber nicht greifen, weil die Grid-Spalte nicht schrumpfen durfte.
- **Auswirkung:** Genau der Fehler, den die eigene Regel ausschließt („breite Tabellen scrollen in
  ihrem eigenen Container, nie das Dokument"). Auf dem Tablet — dem Gerät der Dispo — wandert die
  Navigation beim Scrollen aus dem Bild.
- **Warum es niemand gefunden hat:** `responsive-e2e` prüft Überlauf nur auf der Übersichtsseite.
  Die breiten Tabellenseiten waren in einer schmalen Sidebar-Ansicht nie gemessen worden.
- **Korrektur:** `minmax(0,1fr)`. Nach der Änderung Δ = 0 px in allen fünf Formaten.
- **Status:** behoben

#### Z-19 · Touch-Ziele unter der Mindestgröße, ausgerechnet im Feld
- **Stellen:** `App.tsx` (Tab-Leiste), `pages/Heute.tsx` (Techniker-Auswahl)
- **Befund (Bestätigt, gemessen):** Tab-Leiste **56 × 40 px**, Techniker-Auswahl **31 px** hoch.
  Vorgabe: 44 px (Apple HIG), Android nennt 48 dp. Betroffen ist die Leiste, die der Monteur mit dem
  Daumen bedient, oft im Handschuh und auf der Leiter, und die Auswahl direkt darüber.
- **Korrektur:** beide auf `min-h-11` (44 px); bei den Tabs hält `flex items-center` den
  umbrechenden Text mittig, ohne die Leiste höher zu machen als nötig.
- **Nachweis:** gemessene Boundingbox im Test, nicht die CSS-Klasse.
- **Status:** behoben

### Was geprüft wurde und hielt

- **Vier Zustände vollständig** bei den sechs Listenseiten, die die gemeinsamen Komponenten nutzen
  (Kunden, Angebote, Rechnungen, Offene Posten, Verträge, Lager) — inklusive der Unterscheidung
  „leer" vs. „leer nach Filterung" bei Kunden.
- **Navigationsumschaltung** korrekt in allen fünf Formaten und beiden Ausrichtungen.
- **axe-core** ohne blockierende Verstöße, hell und dunkel (unverändert seit der Erstprüfung).
- **Safe-Area** (Notch/Home-Indikator) im CSS gesetzt und verwendet — **Code-Prüfung, kein echtes
  Gerät**; so steht es auch in der Checkliste.

### Eigener Fehler in dieser Etappe

Ich habe die Frontend-Typprüfung mehrfach mit `npx tsc --noEmit` gefahren und daraus „Typecheck ok"
gemeldet. Das war **wertlos**: die Wurzel-`tsconfig.json` ist eine reine Referenz-Datei mit
`"files": []`, `tsc --noEmit` prüft damit **nichts**. Aufgefallen ist es, weil ein fehlender Import
in `Plan.tsx` durchging. Das Prüftor der Suite ist in Ordnung — es benutzt `tsc -b` (Projektreferenzen,
prüft `src`) und findet den Fehler sofort. Ich habe danach alle Frontend-Änderungen dieser Sitzung mit
`tsc -b --force` erneut geprüft: sauber. Aber „geprüft" hieß bei mir eine Zeit lang „nicht geprüft".

---

## Etappe 3 — Android

### Was hier NICHT ging, und warum

**Der Build ist in dieser Umgebung gesperrt.** Das Android-SDK selbst ließ sich holen
(`dl.google.com/android/repository/…`), aber das Android-Gradle-Plugin liegt in einem anderen Pfad
desselben Hosts, und der ist von der Egress-Richtlinie dieser Sitzung **untersagt**:

```
Could not GET 'https://dl.google.com/dl/android/maven2/com/android/tools/build/gradle/8.13.0/gradle-8.13.0.pom'
Received status code 403 from server: Forbidden
```

Die Anweisung der Umgebung dazu ist ausdrücklich: „Do not retry or route around it — report the
blocked host." Also gemeldet: **gesperrt ist `dl.google.com/dl/android/maven2`** (das Maven-Repo von
Google). Ohne dieses Plugin baut kein Android-Projekt, auch nicht `assembleDebug`.

Damit gilt für Etappe 3 ehrlich: **„baubar" ist hier NICHT bewiesen.** Was ich stattdessen tun
konnte, ist alles, was ohne den Compiler prüfbar ist — und dabei kamen vier Befunde heraus, von
denen zwei einen Release verhindert bzw. Kundendaten betroffen hätten.

### A — Kritisch

#### Z-23 · Android hätte Kundendaten ins private Google-Konto des Monteurs gesichert
- **Stelle:** `frontend/android/app/src/main/AndroidManifest.xml`
- **Befund (Bestätigt, per Code-Lesung belegt):** `android:allowBackup="true"` — der
  Capacitor-Standard, nie hinterfragt. Androids Auto-Backup lädt damit die App-Daten in das
  Google-Drive-Konto **des Gerätenutzers**. Zwei Folgen:
  1. **Datenschutz:** In der App liegen Kundendaten des Betriebs — Namen, Adressen, Anlagen,
     Protokolle, Mängelfotos im lokalen Cache. Die landeten im privaten Google-Konto des Monteurs.
     Das ist eine Weitergabe an einen Dritten ohne Rechtsgrundlage und steht in keinem Verzeichnis
     der Verarbeitungen. *Ich bin kein Anwalt* — die rechtliche Einordnung gehört fachlich geprüft;
     die technische Tatsache steht davon unabhängig.
  2. **Sitzungsübernahme:** Der Refresh-Token liegt im nativen Secure-Storage
     (`frontend/src/api/refreshStore.ts`). Eine Sicherung kann ihn auf ein anderes Gerät tragen;
     wer sie wiederherstellt, ist angemeldet.
- **Korrektur:** `allowBackup="false"`, `fullBackupContent="false"` und
  `res/xml/data_extraction_rules.xml`, das zusätzlich die Gerät-zu-Gerät-Übertragung ausschließt
  (Android 12+ wertet `allowBackup` nur noch für die Cloud-Sicherung aus). Sicherungen dieser App
  haben ohnehin keinen Nutzen: die Daten leben auf dem Server.
- **Status:** behoben (XML-Wohlgeformtheit geprüft; Wirkung im laufenden System **nicht** prüfbar,
  siehe oben — **Glaube ich**)

#### Z-21 · Der Release-Build hätte ein unsigniertes Bundle erzeugt
- **Stelle:** `frontend/android/app/build.gradle`
- **Befund (Bestätigt, per Code-Lesung belegt):** Der `release`-Buildtype hatte **keine**
  `signingConfig`. `gradlew bundleRelease` hätte ein unsigniertes Bundle erzeugt, das die Play
  Console ablehnt — bemerkt hätte man es erst beim Upload, nach dem Bauen.
- **Korrektur:** Signatur verdrahtet, Zugangsdaten **nie im Repo**: entweder
  `app/keystore.properties` (von `.gitignore` erfasst) oder die Umgebungsvariablen
  `WM_KEYSTORE_FILE`/`WM_KEYSTORE_PASSWORD`/`WM_KEY_ALIAS`/`WM_KEY_PASSWORD`. Fehlt beides, bricht
  **nur** der Release-Build mit einer erklärenden Meldung ab; `assembleDebug` läuft weiter.
- **Zum Schlüssel selbst:** bewusst **nicht erzeugt**. Er gehört zu deiner Herausgeber-Identität,
  die Passwörter müssen von dir kommen, und eine Datei aus einer Prüfumgebung darf deine App nie
  signieren. Der Befehl steht in `docs/ANDROID-RELEASE.md`.
- **Status:** behoben (Groovy-Syntax geprüft; die einzige unauflösbare Klasse beim Parsen ist
  `GradleException`, die es nur innerhalb von Gradle gibt — erwartbar)

### B — Hoch

#### Z-22 · Ein Signatur-Schlüssel hätte im Repo landen können
- **Stelle:** `frontend/android/.gitignore`
- **Befund (Bestätigt, per `git check-ignore` belegt):** Die Zeilen `*.jks` und `*.keystore`
  standen **auskommentiert** in der Vorlage. Ein versehentlich dort abgelegter Upload-Key oder eine
  `keystore.properties` mit Passwörtern wäre mitgecommittet worden.
- **Auswirkung:** Wer den Upload-Key hat, kann Updates unter der echten App-Identität
  veröffentlichen. Das ist nicht rückholbar: ohne Play App Signing lässt sich der Schlüssel gar
  nicht tauschen, mit Play App Signing nur der Upload-Key und auch das nur über einen
  Google-Support-Vorgang.
- **Korrektur:** Regeln aktiviert und um `*.p12` und `keystore.properties` erweitert. Gegenprobe:
  `git check-ignore -v` weist beide Dateien als ignoriert aus.
- **Status:** behoben

### C — Mittel

#### Z-24 · versionCode war fest verdrahtet
- **Stelle:** `frontend/android/app/build.gradle`
- **Befund:** `versionCode 1` fest im Repo. Play lehnt jeden Upload ab, dessen `versionCode` nicht
  streng größer ist als der letzte — vor jedem Release hätte man also eine getrackte Datei ändern
  und committen müssen. Genau der Schritt, den man beim dritten Mal vergisst, und dann scheitert
  der Upload nach dem Bauen.
- **Korrektur:** `WM_VERSION_CODE`/`WM_VERSION_NAME` überschreiben die Repo-Werte, die als Default
  bleiben.
- **Status:** behoben

### Geprüft und in Ordnung

- **Berechtigungen:** nur `INTERNET`. Kein `CAMERA` — richtig so, die Fotoaufnahme läuft über den
  System-Dialog (`<input type="file" capture>`), der die Berechtigung selbst hält. Kein Zugriff auf
  Kontakte, Standort oder Speicher.
- **Klartext-HTTP:** ausgeschlossen (`allowMixedContent: false`, Assets über `https://localhost`).
- **App-Icons:** eigene Grafiken in allen fünf Dichten plus adaptives Icon — nicht das
  Capacitor-Standardsymbol.
- **Generierte Artefakte** (`app/src/main/assets/public`, `local.properties`, `dist`) sind alle von
  `.gitignore` erfasst; der Sync in dieser Etappe hat nichts Ungewolltes ins Repo geschrieben
  (per `git status` geprüft).
- **`appId`** `de.wartungsmanager.app` ist gesetzt und im Runbook als nach dem ersten Upload
  unveränderlich markiert.

### Was für „baubar" noch fehlt — auf einer Maschine mit Netzzugang zu Google Maven

```bash
cd frontend
VITE_API_BASE=https://DEIN-SERVER/api/v1 npm run build
npx cap sync android
cd android && ./gradlew assembleDebug     # muss ohne Schlüssel durchlaufen
# und mit hinterlegten Zugangsdaten:
WM_VERSION_CODE=1 ./gradlew bundleRelease
```
Erst wenn diese drei Befehle durchlaufen, ist „Android baubar" belegt. Bis dahin steht es in der
RESTLISTE, nicht unter FERTIG.

---

## Etappe 4 — iOS, so weit ohne Mac möglich

Ergebnis in `docs/pruefbericht/IOS-UEBERGABE.md`. Der Auftrag war ausdrücklich, die
Store-Anforderungen zu **prüfen** statt anzunehmen — das hat einen Blocker aufgedeckt, der nicht nur
iOS betrifft.

### A — Kritisch

#### Z-25 · Keine Kontolöschung in der App — Ablehnungsgrund bei BEIDEN Stores
- **Stelle:** fehlende Funktion (kein Endpunkt, keine Oberfläche)
- **Befund (Bestätigt: Regeln nachgelesen, Code geprüft):** Die App erlaubt offene
  Selbstregistrierung (`POST /auth/register` erzeugt Betrieb + Admin), bietet aber keinerlei
  Möglichkeit, das eigene Konto oder den Betrieb zu löschen. Alle `MapDelete`-Routen betreffen
  Fotos, Kunden, Anlagen, Pläne, Zahlungen — nie das eigene Konto.
  Beide Stores verlangen genau das:
  - **Apple**, Review Guideline **5.1.1(v)**, seit 30. Juni 2022: Wer Kontoerstellung anbietet, muss
    die Löschung **in der App** ermöglichen; Deaktivieren oder Sperren genügt ausdrücklich nicht.
  - **Google Play**, User Data policy, Durchsetzung seit 15. April 2024: Löschung in der App **und**
    über eine Webseite, deren Link ins Data-Safety-Formular gehört.
- **Auswirkung:** Die App würde in der Prüfung abgelehnt — bei Apple wie bei Google. Das ist damit
  ein **Einreichungshindernis für beide Plattformen**, nicht bloß eine iOS-Sache. Für Etappe 3
  heißt das: Android ist auch mit grünem Build nicht store-fähig, solange das fehlt.
- **Warum ich es NICHT umgesetzt habe:** Es ist eine unumkehrbare Löschfunktion, sie erweitert das
  Datenmodell (Löschstatus und Frist am Betrieb), und sie enthält eine Abwägung, die dem Betreiber
  gehört: Rechnungen unterliegen der Aufbewahrungspflicht (GoBD, §147 AO — üblicherweise 10 Jahre),
  und die Freeze-Trigger der Datenbank verhindern das Ändern gestellter Rechnungen bewusst. Google
  erlaubt Aufbewahrung aus regulatorischen Gründen ausdrücklich, **wenn sie offengelegt wird**.
  Die Regeln des Auftrags verlangen für genau solche Fälle Rückfrage: Datenmodell-Änderung vorher
  ankündigen, destruktive Funktionen nicht eigenmächtig bauen. *Ich bin kein Anwalt.*
- **Empfehlung (Variante A, deckungsgleich mit dem, was das Projekt für Kundendaten schon tut):**
  Löschung anstoßen → alle Sitzungen widerrufen, Betrieb gesperrt, 30 Tage Widerrufsfrist → danach
  personenbezogene Daten anonymisieren, Rechnungsbelege ohne Personenbezug für die
  Aufbewahrungsfrist behalten; dazu eine Seite unter der öffentlichen Domain für denselben Weg ohne
  App (Play verlangt den Link) und ein klarer Text im Löschdialog und in der Datenschutzerklärung.
- **Status:** **offen — wartet auf Entscheidung.** Nicht in FERTIG, sondern in der RESTLISTE.

### Was geprüft und verifiziert wurde (statt angenommen)

| Anforderung | Stand | Konsequenz |
|---|---|---|
| **Xcode 26 / iOS-26-SDK** ist Pflicht für Einreichungen | Frist war der **28. April 2026** — sie ist **verstrichen** | Der Mac braucht Xcode 26+; älter kann heute nicht mehr einreichen |
| **`PrivacyInfo.xcprivacy`** für App und Dritt-SDKs, die Required-Reason-APIs nutzen | Pflicht seit 1. Mai 2024; jedes SDK liefert sein eigenes Manifest | Nach `cap add ios` den Privacy Report in Xcode prüfen; betroffen ist genau ein Plugin (`capacitor-secure-storage`). Ob es sein Manifest mitbringt: **Weiß ich nicht** — ohne gebautes Projekt nicht feststellbar |
| **Export-Compliance** | Standard-HTTPS ist der Regelfall | `ITSAppUsesNonExemptEncryption = NO` in die Info.plist, sonst fragt Xcode bei jedem Upload (**Glaube ich**) |
| **App-Privacy-Angaben** | Kein Tracking, keine Werbe-IDs, keine Analytics im Code | „Data Used to Track You" = nein; Kontaktdaten und Nutzungsinhalte sind verknüpft |

### Ehrliche Grenze

`npx cap add ios` ist nie gelaufen — Apple bindet iOS-Builds an macOS. Ob das Projekt baut, ob die
CocoaPods-Versionen passen und ob die Safe-Area am echten Notch sitzt, ist damit **ungeprüft** und
steht in der MAC-LISTE.

---

## Etappe 5 — Deployment-Reife und Generalprobe

Ergebnis in `docs/pruefbericht/GO-LIVE.md`. Kein Docker-Daemon in dieser Umgebung, also war der
Compose-Stapel nicht fahrbar. Alles, was ohne ihn geht, ist **echt gelaufen** — und dabei ist der
Produktions-Guard aus Etappe 1 zum ersten Mal unter echten Bedingungen bestätigt worden:

| Probe | Ergebnis |
|---|---|
| `preflight.sh` gegen die unveränderte Beispieldatei | rot, 8 Beanstandungen — darunter der neue Mail-Guard |
| `preflight.sh` gegen eine ausgefüllte Wegwerf-Konfiguration | grün |
| Frische DB + 51 Migrationen | 31 Tabellen |
| **API-Start in `Production` OHNE `Mail:Host`** | **bricht ab** mit Klartext-Begründung — Z-02 damit nicht nur behauptet, sondern vorgeführt |
| API-Start in `Production` mit vollständiger Konfiguration | `/health` ok, `/health/ready` 200, `/api/version` v1 |
| `deploy/smoke-test.mjs` gegen diese Instanz | grün bis zum **gerenderten PDF (52 767 Bytes)** |
| Rate-Limit `/auth/login`, Produktions-Defaults | 429 nach 9 Fehlversuchen |

**Nicht belegt:** Zusammenspiel der Container, Caddy mit echtem TLS, Backup-Dienst als Dauerläufer,
Off-Site-Spiegel. Steht so in GO-LIVE.md.

### Zwei Härtungen bewusst NICHT ausgeliefert

Caddy setzt `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy` und bei TLS automatisch
HSTS. Es fehlen **Content-Security-Policy** und **Permissions-Policy**. Beide wären sinnvoll — die
App rendert vom Nutzer eingegebene Texte in HTML und PDF, das Escaping ist die erste, eine CSP wäre
die zweite Reihe. Ich habe sie **nicht** gesetzt: eine falsche Richtlinie macht die App unbedienbar
(Mangelfotos brauchen `blob:`, React/Tailwind brauchen Inline-Styles), und ohne Docker und echtes
TLS kann ich hier nichts davon prüfen. In GO-LIVE.md steht stattdessen ein konkreter Vorschlag mit
`Report-Only`-Zwischenschritt und der Liste dessen, was danach im Browser zu prüfen ist.
Etwas ungeprüft scharfzuschalten wäre genau die Art Änderung, die dieser Auftrag ausschließt.

---

## Etappe 6 — Abschluss, Nachweise, Merge-Entscheidung

Ergebnis in `docs/pruefbericht/RELEASE-STATUS.md` (drei Listen: FERTIG mit Beleg · RESTLISTE
Server/Domain/Entscheidung · MAC-LISTE) und `docs/pruefbericht/GERAETE-CHECKLISTE.md`.

### Z-26 — der sporadische Fehlschlag im Offline-Start, und was wirklich daran kaputt war

Dieser Punkt ist der ehrlichste im ganzen Bericht, deshalb ausführlich.

**Beobachtung.** `offline-start-e2e` fiel in etwa **drei von sechs Vollläufen** aus, **nie** im
isolierten Lauf, **nie** im reinen E2E-Lauf, auch nicht unter erzwungener CPU-Last. Der
Produktcode war zwischen einem roten und einem grünen Lauf **byteweise identisch** (verglichen).

**Was ich NICHT getan habe:** die Wartezeit hochdrehen, einen Retry einbauen, den Test
überspringen. Alle drei hätten den Befund versteckt statt ihn zu klären — und der Auftrag verbietet
genau das. Stattdessen habe ich den Fehlerzweig des Tests zu einer **Beweisaufnahme** ausgebaut:
sichtbarer Seitentext, URL, Inhalt der Outbox und — entscheidend — ob die Checkliste im Moment des
Fehlschlags noch im Cache liegt.

**Was die Beweisaufnahme geliefert hat** (aus einem roten Lauf):

```
[DIAGNOSE] Outbox=(leer)
[DIAGNOSE] Seitentext="… Diese Aufgabe wurde offline noch nie geöffnet — ei…"
```

Das ist eine harte Tatsache: der Klick hat `OfflineChecklistMissingError` ausgelöst, **obwohl der
Test die Existenz der Checkliste im Cache unmittelbar vorher nachgewiesen hatte**. Der Cache wurde
also **nicht verwertet**. Das ist kein Testfehler, das ist der Weg, den der Monteur im Funkloch geht.

**Die Suche danach hat zwei echte Fehler im Produktcode gefunden** — beide für sich genommen
ausreichend, um genau dieses Symptom zu erzeugen:

| | Fehler | Warum das im Feld weh tut |
|---|---|---|
| a | `IdbStore` öffnete seine IndexedDB-Verbindung **einmal** im Feld-Initialisierer (`private dbp = openDb()`) und behielt das Promise. Ein **einziger** gescheiterter Öffnungsversuch machte diese Store-Instanz für den **Rest der Sitzung** unbrauchbar — jeder spätere `get`/`set` scheiterte sofort wieder am gemerkten abgelehnten Promise, ohne dass je ein Neuversuch stattgefunden hätte. Dasselbe bei einer Verbindung, die der Browser nachträglich schließt (Speicherdruck, `versionchange`, Storage-Bereinigung). | `createCachedRead` legt **je Leser** eine eigene Store-Instanz an — eine je Aufgabe für die Checklisten. Eine kaputte Instanz heißt: **diese** Aufgabe lässt sich offline nie mehr starten, bis die App neu geladen wird. |
| b | `createCachedRead` rief den Cache **ungeschützt** auf: `const cached = await store.get(...)`. Scheiterte der Cache selbst, wurde **sein** Fehler geworfen statt des Netzfehlers. Der Aufrufer konnte „offline" dann nicht mehr erkennen. | Der Rettungsweg riss den Hauptweg mit. Ein Speicherproblem sah aus wie ein beliebiger Fehler. |

**Korrektur.** (a) Die Verbindung wird beim ersten Zugriff geöffnet und wiederverwendet, ein
Fehlschlag aber **nicht** dauerhaft gemerkt; `onclose`/`onversionchange` lassen den Merker fallen;
eine unbrauchbar gewordene Verbindung führt zu **genau einem** Neuversuch mit frischer Verbindung
(alle vier Operationen sind dafür wiederholbar). Zusätzlich behandelt `openDb()` jetzt `onblocked`
— vorher blieb das Promise in diesem Fall **ewig** hängen, weder erfolgreich noch gescheitert, und
mit ihm jeder Wartende. (b) Der Cache-Zugriff im Netzfehler-Zweig ist gekapselt: ein kaputter Cache
bedeutet höchstens „kein gespeicherter Stand", nie „anderer Fehler".

**Belegt durch 5 neue Vitest-Tests** (`src/lib/__tests__/idb.test.ts`, `offlineReads.test.ts`):
gegen den alten Code **4 rot**, gegen den neuen **alle grün**. jsdom bringt kein IndexedDB mit und
`fake-indexeddb` ist bewusst keine Abhängigkeit dieses Projekts — die Tests fahren gegen eine
kleine, im Test selbst definierte Attrappe, die genau die drei realen Wege nachstellt: Öffnen
scheitert, Öffnen ist blockiert, Verbindung wird nachträglich geschlossen.

**Und jetzt die Ehrlichkeit dazu.**

- **Bestätigt:** Beide Fehler existierten, beide sind behoben, die Behebung ist testbelegt.
- **Bestätigt:** Der Cache wurde im roten Lauf nicht verwertet — das steht im Seitentext.
- **Unsicher:** Ob **genau** diese beiden Fehler der Grund für **genau diesen** Fehlschlag waren.
  Die Zusatzmessung „liegt die Checkliste im Moment des Fehlschlags noch im Cache?" habe ich erst
  nach dem letzten roten Lauf eingebaut; sie hat seither **nicht mehr ausgelöst**. Der Beweis, der
  die Frage endgültig entscheiden würde, steht also noch aus.
- **Weiß ich nicht:** warum der Fehlschlag nur im Volllauf auftrat und nie isoliert.

Die Diagnose bleibt deshalb **im Test stehen**. Tritt es wieder auf, sagt die nächste rote Ausgabe
in einer Zeile, ob der Eintrag weg war oder der Lesepfad ihn nicht verwertet hat. Ein Flake
„weggedreht" zu haben, indem man ihn nicht mehr sieht, wäre kein Ergebnis.

### Abschluss-Testlauf

Voller `run-all-tests.sh` nach der Korrektur:

```
✅ SQL-Suite   ✅ .NET-Integration   ✅ .NET-Unit
✅ Frontend-Typecheck   ✅ Vitest   ✅ Gesammelte E2E (31)
GESAMT: GRÜN — alle Testebenen bestanden.
```

Zusätzlich **drei weitere Vollläufe** hintereinander zur Beobachtung des Flakes — Ergebnis im
Testprotokoll, Abschnitt 10.

### Merge-Entscheidung

Regel des Auftrags: **kein Merge von rotem Stand.** Der Stand ist grün, also wird gemerged.
Force-Push und History-Rewrite auf dem Remote finden nicht statt — der Merge ist ein normaler,
vorwärtsgerichteter Commit.
