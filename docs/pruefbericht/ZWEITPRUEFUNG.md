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

Der größte Teil dieser Etappe ging in **eine einzige Frage**: warum wird der Testlauf sporadisch
rot? Die Jagd hat drei echte Fehler zutage gefördert, zwei meiner eigenen Hypothesen widerlegt und
am Ende bei einer Ursache geendet, die ich selbst verschuldet hatte. Das steht hier vollständig,
weil der halbe Bericht sonst eine Erfolgsgeschichte wäre, die nicht stattgefunden hat.

### Der Weg — mit allen Sackgassen

**Beobachtung.** `offline-start-e2e` fiel in etwa der Hälfte der Vollläufe aus, **nie** isoliert,
**nie** im reinen E2E-Lauf. Der Produktcode war zwischen einem roten und einem grünen Lauf
byteweise identisch.

**Was ich NICHT getan habe:** Wartezeit hochdrehen, Retry einbauen, Test überspringen. Alle drei
hätten den Befund versteckt. Stattdessen habe ich den Fehlerzweig des Tests zu einer
**Beweisaufnahme** ausgebaut — Seitentext, URL, Outbox, Cache-Inhalt, später auch der komplette
API-Verkehr und die Browser-Konsole.

**Erste Spur (bestätigt, aber irreführend).** Im roten Lauf stand auf der Seite „Diese Aufgabe
wurde offline noch nie geöffnet", obwohl der Cache nachweislich **12 Positionen** enthielt. Der
Schluss „der Lesepfad verwertet den Cache nicht" war naheliegend — und falsch. Er hat mich aber zu
zwei echten Fehlern geführt.

### Z-26 — Offline-Speicher: ein Fehlschlag war endgültig · **behoben, testbelegt**

`IdbStore` öffnete seine IndexedDB-Verbindung **einmal** im Feld-Initialisierer
(`private dbp = openDb()`) und behielt das Promise. Ein **einziger** gescheiterter Öffnungsversuch
machte diese Store-Instanz für den **Rest der Sitzung** unbrauchbar: jeder spätere Zugriff
scheiterte sofort am gemerkten abgelehnten Promise, ohne dass je ein Neuversuch stattfand.
Dasselbe bei einer Verbindung, die der Browser nachträglich schließt (Speicherdruck,
`versionchange`, Storage-Bereinigung). Weil `createCachedRead` **je Leser — also je Aufgabe —**
eine eigene Instanz anlegt, hieß das im Feld: *diese* Aufgabe lässt sich offline nie mehr starten.

Zwei weitere Fehler an derselben Stelle: `openDb()` behandelte `onblocked` nicht und hing dort
**ewig** — weder erfolgreich noch gescheitert, und mit ihm jeder Wartende. Und `createCachedRead`
rief den Cache ungeschützt auf: scheiterte er selbst, wurde **sein** Fehler geworfen statt des
Netzfehlers, sodass der Aufrufer „offline" nicht mehr erkennen konnte.

**Belegt:** 5 neue Vitest-Tests gegen eine im Test definierte IndexedDB-Attrappe (jsdom hat kein
IndexedDB, `fake-indexeddb` ist bewusst keine Abhängigkeit). Gegen den alten Code **4 rot**, gegen
den neuen alle grün.

**Nicht die Ursache des Flakes.** Der Fehlschlag trat mit dieser Korrektur erneut auf. Das war
markiert als „unsicher" — die Markierung hat sich ausgezahlt.

### Z-27 — der E2E-Runner beendete seine Server nicht · **behoben, hart belegt**

Harter Beleg aus der Prozessliste nach drei Vollläufen:

```
8574  01:23:19  node .../vite --port 5173 --strictPort
8803  01:22:54  node .../vite preview --port 4173 --strictPort
```

Zwei Vite-Prozesse, **seit 1 h 23 min** — also seit dem ersten Lauf — und weiter antwortend.
`start_server` merkte sich mit `$!` die PID der Subshell, in der `npx vite` lief. `npx` startet
`sh -c vite`, das startet `node .../vite`. Das `kill` traf nur `npx`.

Die Folgen sind schlimmer als ein Prozess zu viel:

* Der nächste Start mit `--strictPort` scheiterte mit „Port already in use" — und `wait_for` bekam
  trotzdem eine Antwort, nämlich vom **fremden** Server aus einem früheren Lauf. Der Lauf testete
  weiter, gegen einen Stand, der nicht der Arbeitsstand war. **In Profil C hieß das: der
  Mock-Build wurde nie ausgeliefert, die axe-Prüfung lief gegen den real-Build.**
* Ein stundenalter Dev-Server sammelt die HMR-Verbindung jeder je geöffneten Testseite an.

**Korrektur:** rekursives Beenden des ganzen Prozessbaums (`kill_baum`), Port-frei-Pflicht **vor**
jedem Start mit hartem Abbruch statt stillem Danebentesten, bewiesene Portfreigabe beim Stoppen,
Start über den direkten Binärpfad mit `exec` statt über `npx`. Gilt für `run-all-e2e.sh` **und**
`run-e2e.sh` — letzterer hinterließ die Server, die spätere Vollläufe vergifteten.

**Das stellt ältere Aussagen in Frage.** Ergebnisse aus Profil B und C (`offline-reload-e2e`,
`a11y-e2e`, `responsive-e2e`, `reschedule-portal-e2e`) können gegen den jeweils anderen Build
entstanden sein. Nach der Korrektur sind sie neu erhoben und grün.

### Z-28 — ungeschlossene Prüf-Verbindungen · **Hygiene, ausdrücklich KEIN Fix**

17 IndexedDB-Verbindungen in 12 E2E-Skripten wurden nie geschlossen, eine davon in einem
`waitForFunction`, das auf `requestAnimationFrame` pollt (~60/s). Das sah nach der Ursache aus.

**Widerlegt durch ein gezieltes Experiment:** eine Seite hat **2000** Verbindungen geöffnet und
keine geschlossen — alle erfolgreich, und die **zuerst** geöffnete Verbindung („die der App")
blieb danach voll benutzbar. Die `close()`-Aufrufe und `polling: 250` bleiben trotzdem drin, weil
eine Sonde aufräumen soll. Als Ursachenbehebung wird das **nicht** geführt.

### Z-29 — der Offline-Start hing am Fehlergrund statt an der Vorlage · **behoben, testbelegt**

In `Heute.starten()` stand ein leeres `catch {}`. `getCachedChecklist` zieht den Cache
ausschließlich bei `ApiError(0)`; jede andere Ursache reichte sie durch, der Grund wurde wortlos
verschluckt, die Vorlage blieb leer. Auf dem Bildschirm stand dann „Diese Aufgabe wurde offline
noch nie geöffnet" — **auch wenn die Vorlage im Cache lag**. Für den Monteur heißt das: er kann
die Wartung nicht anfangen, obwohl alles Nötige auf dem Gerät ist.

Für die Frage „kann hier offline gestartet werden?" zählt nur eines: liegt eine Vorlage vor.
Neu ist `gecachteCheckliste()` — liest ausschließlich den Cache, ohne Netz — und `starten()` weicht
darauf aus, wenn der Abruf aus **irgendeinem** Grund scheitert. Der Grund wird protokolliert statt
verschluckt.

**Belegt:** 2 neue Komponententests. Gegen den alten Code ist der erste rot, gegen den neuen sind
beide grün; der zweite hält fest, dass die ehrliche Meldung stehen bleibt, wenn wirklich keine
Vorlage da ist.

### Und die eigentliche Ursache des sporadischen Rots: **ich selbst**

Die Maschine hat **4 Kerne**. Ich habe während der Testläufe parallel den ganzen Vitest-Satz,
`tsc -b --force` und ein Playwright-Experiment gefahren. Alle roten Ergebnisse hatten dieselbe
Form: „ein Element erschien nicht innerhalb von 15–20 s" — an **drei verschiedenen Stellen** in
**drei verschiedenen Tests** (`offline-start`, `kernpfad` beim Abschluss-Knopf,
`offline-batch-schedule` schon beim Warten auf die Navigation nach dem Login). Ein Produktfehler
an einer Stelle kann das nicht erklären; CPU-Konkurrenz kann es.

**Gegenprobe:** fünf Vollläufe hintereinander, ohne dass parallel gerechnet wurde.

| Lauf | Ergebnis |
|---|---|
| 1 | grün, 31/31 E2E |
| 2 | grün, 31/31 E2E |
| 3 | grün, 31/31 E2E |
| 4 | **rot** — aber mit einer **echten** Ursache, siehe Z-30 |
| 5 | grün, 31/31 E2E |

**Einordnung: Glaube ich** — nicht „bestätigt". Ich habe die Konkurrenz nicht kontrolliert
zugeschaltet und den Fehlschlag damit erzwungen; das wäre der saubere Beweis gewesen. Was dafür
spricht: die drei Zeitüberschreitungen sind in **neun** aufeinanderfolgenden Läufen ohne
Parallellast kein einziges Mal wieder aufgetreten. Der Diagnose-Block bleibt trotzdem im Test.

**Was ich daraus mitnehme:** Ein Flake ist nicht automatisch ein Produktfehler. Ich habe zweimal
eine Ursache behauptet, die keine war — beide Male hat mich nur die eigene Konfidenz-Markierung
davor bewahrt, es als erledigt zu verkaufen. Und ich habe die Messung selbst gestört, während ich
sie durchführte.

### Z-30 — zwei Knöpfe mit demselben Namen · **behoben, mit Prüfung dagegen**

Der einzige rote Lauf der sauberen Serie hatte eine echte Ursache:

```
strict mode violation: getByRole('button', { name: 'Artikel anlegen' }) resolved to 2 elements
```

Kopfzeile und Leerzustand trugen dieselbe Beschriftung. Ob beide gleichzeitig gerendert sind,
hängt am Ladezeitpunkt — daher mal grün, mal rot. **Das ist derselbe Fehler wie P-06 aus der
Erstprüfung**, der den `material-rechnung-e2e` damals monatelang wirkungslos gemacht hatte, ohne
dass es jemandem auffiel.

Betroffen: `Lager.tsx` (zweifach) und `Vertraege.tsx` (dreifach — Kopfzeile, Leerzustand,
Formular-Knopf). Korrigiert durch eigene Beschriftungen („Ersten Artikel anlegen", „Ersten Vertrag
anlegen", Formular-Knopf „Anlegen") und eine `data-testid` nach der Projektregel
`bereich-element-aktion`. `getByRole(name)` sucht per **Teilstring** — ohne die testid hätte der
Test weiterhin beide getroffen.

Zweimal derselbe Fehler heißt: eine Prüfung gehört her. `EindeutigeKnopfnamen.test.ts` prüft
**statisch** über den Quelltext aller Seiten, ob eine Leerzustands-Beschriftung mit einem anderen
Knopf derselben Seite kollidiert. Bewusst nicht im Browser: dort sind Dubletten oft legitim (jede
Tabellenzeile hat ihr „Bearbeiten"), und eine Prüfung, die ständig falsch anschlägt, wird früher
oder später aufgeweicht.

*Nebenbemerkung zur Prüfung selbst:* ihr erster Anlauf war **wertlos** — der Regex zerbrach am
`=>` im `onClick` und meldete grün, obwohl ich die Dublette zum Test wieder eingebaut hatte. Ein
Test, den man nicht rot gesehen hat, ist kein Test. Ersetzt durch einen Scanner mit Klammer- und
Anführungszeichen-Tiefe, danach rot/grün nachgewiesen.

### Abschlussserie und Merge-Entscheidung

Nach Z-30, **vier Vollläufe hintereinander ohne Parallellast**:

| Lauf | Ergebnis |
|---|---|
| 1 | **grün** — alle sechs Ebenen, 31/31 E2E |
| 2 | **grün** — alle sechs Ebenen, 31/31 E2E |
| 3 | **grün** — alle sechs Ebenen, 31/31 E2E |
| 4 | **grün** — alle sechs Ebenen, 31/31 E2E |

Regel des Auftrags: **kein Merge von rotem Stand.** Die Bedingung ist erfüllt — gemerged wird
nach `master`, als vorwärtsgerichteter Merge. Kein Force-Push, kein History-Rewrite.

---

## Nachtrag — die beiden offenen Entscheidungen, umgesetzt

Beide Punkte aus der RESTLISTE, die eine Entscheidung brauchten, sind entschieden („nach deiner
Empfehlung") und gebaut. Damit ist die Liste „braucht eine Entscheidung von dir" leer bis auf
zwei reine Risikofragen (age-Verschlüsselung, Play App Signing).

### Z-5 — Verschiebe-Token: Ablauf und Widerruf · **umgesetzt, testbelegt**

**Der Befund.** Der login-lose Verschiebe-Link war ein reines HMAC über die Aufgaben-Id — ohne
Ablauf und ohne Widerruf. Wer den Link einmal hatte (weitergeleitete Mail, Postfach-Backup, Blick
über die Schulter), konnte die Termindaten dieses Kunden **auf unbestimmte Zeit** einsehen, und es
gab keinen Weg, das abzustellen. Der Link ist unauthentifiziert; er ist die einzige Sicherung
dieses Pfades.

**Ablauf.** Neues Token-Format `r2.{taskId}.{iat}.{sig}` — der Ausstellzeitpunkt steckt **signiert**
im Token, Lebensdauer 90 Tage (`Reschedule:TokenDays`). Kein Datenbankzugriff nötig. Ein Token aus
der Zukunft wird ebenfalls abgelehnt (verstellte Uhr oder Gebastel am Zeitstempel).

**Beim Bauen gefunden:** Das Präfix `r2` ist **mitsigniert** und das ist keine Kosmetik. Ohne es
wäre die signierte Zeichenkette `{guid}.{zahl}` — **exakt die Form des Feed-Tokens**, mit
demselben Geheimnis signiert. Ein Feed-Token hätte hier eine gültige Signatur ergeben. Dafür gibt
es jetzt einen eigenen Test.

**Widerruf.** Migration 052 ergänzt `maintenance_task.reschedule_revoked_before`. Ein Token gilt
nur, wenn sein Ausstellzeitpunkt danach liegt. Endpunkt `POST /tasks/{id}/reschedule-link/revoke`
(Büro/Admin, auditiert) plus ein Bedienelement in der Aufgabenliste — ohne Knopf wäre der Widerruf
unbenutzbar gewesen.

**Übergangsfrist.** Alt-Token gelten weiter (`Reschedule:AcceptLegacyTokens`, Standard an), damit
bereits verschickte Erinnerungs-Mails nicht über Nacht tote Links enthalten. Jede Nutzung wird
protokolliert, man sieht also, wann keine mehr kommen; das Abschalten steht als Punkt in
`GO-LIVE.md`. **Aber:** bei gesetztem Wasserzeichen sind Alt-Token **immer** tot — sie können ihr
Alter nicht belegen, und jede andere Auslegung würde den Widerruf aushebeln. Fail-closed.

**Belege.** 11 neue Unit-Tests, davon zwei per **Mutationsprobe** abgesichert (Widerruf ausgehebelt
⇒ rot). 7 neue Integrationstests gegen echte API und Datenbank, inklusive Mandantentrennung und
Rollenprüfung.

*Anmerkung zum Vorgehen:* der erste Lauf der Integrationstests war **komplett rot**, weil ich das
Feed-Secret als Konstante genommen hatte statt es aus dem Host zu lesen. Aufgefallen ist das nur
durch die Gegenproben („muss durchgehen") — ohne sie wären fünf Tests grün gewesen, die in
Wahrheit nur bewiesen hätten, dass ein falsch signierter Token abgelehnt wird.

### Z-25 — Konto- und Betriebslöschung · **umgesetzt, testbelegt**

**Der Befund.** Die App erlaubte Selbstregistrierung, bot aber keine Möglichkeit, das eigene Konto
zu löschen. Apple (Review Guideline 5.1.1(v)) und Google (User Data policy) verlangen beide die
Löschung **in der App**; „deaktivieren" genügt ausdrücklich nicht. Das war der einzige Punkt, der
eine Store-Einreichung **unabhängig von Hardware** blockiert hätte.

**Variante A, wie empfohlen: anonymisieren statt löschen.** „Alles löschen" ist hier nicht
zulässig — Rechnungen unterliegen der Aufbewahrungspflicht (GoBD, §147 AO), und die Freeze-Trigger
sperren gestellte Rechnungen bewusst gegen Änderung. Google erlaubt genau dafür eine Ausnahme,
**wenn sie offengelegt wird**. Der Weg ist derselbe, den das Projekt für Kundendaten schon geht
(Migration 026).

**Ablauf:** Admin öffnet Einstellungen → „Betrieb und Konto löschen" → tippt den Betriebsnamen
**zeichengenau** ein (bewusst kein Ja/Nein-Dialog) → 30 Tage Widerrufsfrist mit Banner und
Widerrufs-Knopf → am Stichtag anonymisiert der Nachtjob Nutzer, Kunden, Objekte, Protokolle, Fotos
und Betriebsdaten. Rechnungsbelege bleiben ohne Personenbezug.

**Warum 30 Tage:** Die Frist schützt vor dem Fehlklick **und** davor, dass ein übernommenes Konto
in derselben Minute unwiederbringlich zerstört wird. Der Betrieb arbeitet in dieser Zeit normal
weiter — der echte Betreiber sieht den Banner und kann eingreifen.

**Datenmodell (vorher angekündigt):** Migration 053 ergänzt `organization` um
`deletion_requested_at`, `deletion_requested_by`, `deletion_effective_on`, `deleted_at` sowie die
Funktion `anonymize_organization(uuid)` (`SECURITY DEFINER`, Owner `wm_migrator`, gleiches
Bypass-Muster wie `anonymize_customer`). Keine Spalte gelöscht, keine umgedeutet.

**Sicherheit:** Alle Tabellen tragen `FORCE ROW LEVEL SECURITY` — auch der Eigentümer unterliegt
der Mandantentrennung. Die Anonymisierung kann deshalb niemals einen fremden Betrieb treffen,
selbst wenn die Auswahl fehlerhaft wäre. Ein eigener Test prüft das mit zwei Betrieben, die
denselben Namen tragen.

**Belege.** 7 Integrationstests gegen echte API und Datenbank: Frist von 30 Tagen, Widerruf,
falsch getippter Name (vier Varianten, mit Gegenprobe), zweiter Antrag verlängert die Frist nicht,
Techniker und Büro dürfen nicht, fremder Betrieb bleibt unberührt, keine vorzeitige Ausführung,
Anonymisierung wirkt, zweiter Job-Lauf schlägt nicht erneut zu, danach keine Anmeldung mehr.
Dazu `konto-loeschen-e2e` — ein Browser-Durchstich, der genau den Weg geht, den ein Store-Prüfer
gehen würde, inklusive Serverabgleich statt Bildschirm-Glaube.

**Was du noch selbst tun musst:** die Aufbewahrung der Rechnungsbelege in **deiner
Datenschutzerklärung** und im **Data-Safety-Formular bei Google** benennen. Google erlaubt die
Ausnahme, aber nur wenn sie dasteht. *Ich bin kein Anwalt* — Fristen und Formulierung gehören
fachlich abgesegnet. Der Text im Löschdialog nennt sie bereits, die Datenschutzerklärung ist deine.

### Was die Suche nach dem letzten roten Test noch zutage gefördert hat

Nach Z-5 und Z-25 war `offline-browse-e2e` im Volllauf sporadisch rot. Die Jagd danach
hat **vier weitere Befunde** ergeben, zwei davon echte Produktfehler. Der Reihe nach,
weil der Weg zeigt, warum man einen roten Test nicht wegdrehen darf.

**Z-31 — Testsonde legte die Datenbank falsch an, und mein eigener Fix war zu hart.**
Die Sonde öffnete `indexedDB.open('wm-offline')` ohne Version. Das legt eine nicht
vorhandene Datenbank bei Version 1 an — ohne Stores, also genau das, was der Kommentar
in der Datei zu verhindern behauptete. Gewinnt die Sonde das Rennen, muss die App von 1
auf 6 hochziehen, und solange die Sonden-Verbindung offen ist, ist das Upgrade blockiert.
Dazu kam: mein `onblocked`-Zweig aus Z-26 lehnte **sofort** ab. Im Betrieb heißt
blockiert aber meist „ein zweiter Tab mit der alten Version nach einem Deploy" — der
bricht gleich weg, und dann feuert `onsuccess` doch noch. Jetzt: kurze Gnadenfrist,
danach aufgeben. Der Hänger, den Z-26 behoben hat, bleibt ausgeschlossen.

**Z-32 — das Log des Dev-Servers war immer weg.** Dev- und beide Preview-Server
schrieben in **dieselbe** Datei; der letzte gewann. Ausgerechnet das Log des Servers,
unter dem die meisten E2E laufen, war am Ende jedes Laufs überschrieben. Das hat diese
Suche unnötig verlängert. Jetzt bekommt jedes Profil sein eigenes Log.

**Z-33 — ein gescheitertes Cache-Schreiben kippte den erfolgreichen Abruf.**
In `createCachedRead` stand `await store.set(...)` im **selben `try`** wie der Abruf.
Scheiterte das Spiegeln in den Offline-Cache (IndexedDB voll, Verbindung weg,
Speicher-Richtlinie des Browsers), riss es den **erfolgreichen** Lesevorgang mit: der
Nutzer sah einen Ladefehler, obwohl der Server sauber geantwortet hatte. Der Cache ist
ein Zugewinn, keine Vorbedingung. Testbelegt, rot gegen den alten Code.

**Z-34 — gleicher `queryKey`, verschiedene Abruffunktion. Der eigentliche Fehler.**

React Query schlüsselt seinen Cache **allein über den queryKey**. Fünf Seiten teilen
sich `['tasks']`, aber mit zwei verschiedenen Abruffunktionen:

| Seite | Abruffunktion | Offline-Spiegel |
|---|---|---|
| Dashboard, Plan | `tasksApi.list` | **nein** |
| Heute, Aufgaben, Einsatzplan | `cachedTaskList` | ja |

Wer den Abruf **zuerst** auslöst, bestimmt die Funktion; alle anderen bekommen die Daten,
ohne ihre eigene je auszuführen. Konkret: **wer über die Übersicht einsteigt — die
Startseite — und dann auf „Heute" geht, bekommt die Aufgabenliste nie in den
Offline-Speicher gespiegelt.** Der Monteur fährt ohne Daten los, und nichts weist darauf
hin. Das ist genau das Versprechen, das die App im Funkloch geben soll.

Die Messung passte exakt: `GET /api/v1/tasks` lieferte **200**, die Datenbank stand mit
Version 6 und allen Stores da, der Schlüssel `tasks` war leer — und in der Konsole
**keine** Schreibfehler-Warnung, weil gar nicht geschrieben wurde. Erst dieses
*Fehlen* einer Meldung war der Hinweis; Z-33 hatte die Warnung überhaupt erst möglich
gemacht.

Korrektur: alle Beobachter desselben Schlüssels nutzen dieselbe Abruffunktion. Dazu eine
**statische Prüfung** (`GleicherQueryKey.test.ts`), die auf Anhieb eine **zweite**
Fundstelle aufdeckte — `['technicians']` wurde in `Plan.tsx` ungecacht geholt, während
drei andere Seiten die gecachte Variante nutzen.

**Dritte Fundstelle derselben Familie.** Nach P-06 (Erstprüfung) und Z-30 bei
Knopfbeschriftungen ist das nun zum dritten Mal dasselbe Muster: *derselbe Bezeichner,
unterschiedlich benutzt, und der Unterschied fällt nur unter bestimmten Reihenfolgen
auf.* Deshalb steht dagegen wieder eine Prüfung und nicht nur eine Korrektur.

**Abschlussserie nach Z-34:** vier Vollläufe hintereinander, alle grün, 32/32 E2E.

---

## Zyklus-1-Abschluss + Regressions-Nachweis (Totalprüfung v4, 2026-07-27)

Nach allen Fixes/Features dieser Runde — Frontend-Tiefenprüfung (43 Funde), Deploy/Ops
(7 Funde), 3 freigegebene Features (Signing, Letzter-Admin-Schutz, Client-Telemetrie),
Android Debug+Release, iOS bis Mac-Grenze — **voller Testlauf über ALLE Ebenen, lokal grün:**

| Ebene | Ergebnis |
|---|---|
| SQL-/RLS-Suite (`db/tests/run_tests.sh`) | ✅ grün (RLS-Isolation, Freeze-Race, Dedup, DSGVO, Auth, Overlap, Audit-Append-only) |
| .NET Unit (`Wm.Tests`) | ✅ **289 bestanden, 0 fehlgeschlagen** |
| .NET Integration (`Wm.IntegrationTests`, echte DB) | ✅ **346 bestanden, 0 fehlgeschlagen** (inkl. neu: UserServiceTests Letzter-Admin, ClientErrorsEndpointTests) |
| Frontend Typecheck (`tsc -b`) | ✅ grün |
| Frontend Vitest | ✅ **252 bestanden**, 12 skip (inkl. neu: idb-Wipe, money-Rundung, berlinDay, reminderLeadDays hex, clientErrors-Reporter) |

Das ist der Zyklus-2-Kern („alles erneut prüfen, inkl. eigener Fixes") auf Verifikationsebene:
keine Regression durch die Runde-1-Änderungen. Browser-E2E (`frontend/e2e`) braucht 3 Server-
Profile + Browser und lief in dieser Umgebung nicht mit; CI fährt sie (Job `durchstich` + `frontend`).

**Konfidenz:** Bestätigt (ausgeführt, Zähler oben). Offen für den vollen Zyklus 2: erneute
Brillen-Lesung der in Runde 1 geänderten Dateien durch Subagenten (nicht nur Testlauf), dann Zyklus 3.

---

## Unabhängiges Verifikations-Gate (2026-09-09, frischer Container)

Zweck: die „alles grün"-Aussage aus STATUS/RELEASE-STATUS **nicht übernehmen, sondern von Grund
auf neu erheben** (AUFTRAG, Epistemik: frühere Ergebnisse sind überprüfungsbedürftig; ein „fertig"
ohne eigenen Beleg zählt nicht). Geprüfter Stand: **`master` @ `77a7660`** (= `origin/master`).

**Umgebung (ehrlich benannt):** frischer, kurzlebiger Container **ohne Docker**. PostgreSQL wurde
als **Wegwerf-Cluster** lokal hochgezogen (PG 16, `initdb` + `pg_ctl`, `trust` nur für
`127.0.0.1`) — regelkonform („lokale Testläufe nur gegen Wegwerf-Datenbanken"). Echtes Chromium aus
`/opt/pw-browsers/chromium` (`WM_CHROMIUM`), `dotnet 10.0.110`, `node v22.22.2`.

**Alle sechs Ebenen, jede mit ihrem Kommando (R25):**

| Ebene | Kommando | Ergebnis |
|---|---|---|
| SQL-/RLS-Suite | `bash db/tests/run_tests.sh` | ✅ grün (rc 0) — RLS-Isolation, Freeze-Race, Dedup, DSGVO-Anonymisierung, Auth-RLS, Portal-Scope, Overlap, Audit-Append-only |
| .NET Unit | `dotnet run --project backend/tests/Wm.Tests` | ✅ **327 bestanden, 0 fehlgeschlagen** (33 Suiten) |
| .NET Integration | `dotnet test backend/tests/Wm.IntegrationTests` | ✅ **375 passed, 0 failed** (5 m 51 s; inkl. echte-Chromium-PDF-Tests) |
| Frontend Typecheck | `npx tsc -b` | ✅ grün (rc 0) |
| Frontend Vitest | `npx vitest run` | ✅ **296 passed, 12 skipped** (47 Dateien, 1 skip) |
| Browser-E2E | `bash frontend/e2e/run-all-e2e.sh` | ✅ **GESAMT GRÜN (32/32 E2E)** über alle 3 Server-Profile (Dev :5173, Preview-Real :4173 mit SW, Preview-Mock :4173 axe-core) |

Damit ist auch die offene Stelle des v4-Zyklus-1-Abschlusses („Browser-E2E lief in dieser Umgebung
nicht mit") **geschlossen**: die 32 E2E liefen hier vollständig grün.

**Ehrlichkeitsnotiz — die Z-27-Familie kam wieder (und wurde wieder eingefangen).** Der erste
E2E-Startversuch lief über einen `nohup`-Hintergrund-Wrapper, der sich löste: der Batchtreiber
meldete „fertig (exit 0)", während `run-all-e2e.sh` **abgekoppelt weiterlief**. Ein zweiter Start
erzeugte so **zwei parallele E2E-Läufe auf derselben einen DB und denselben Ports** — genau das
verwaiste-Server-Muster, das RELEASE-STATUS §1 (Z-27) beschreibt. Erkannt über `ps`/`ss`
(zwei `run-all-e2e.sh`, API + Vite noch am Leben), alle Reste hart beendet, Ports als frei belegt,
danach **ein einziger, sauber verfolgter Vordergrundlauf** — dessen Ergebnis (32/32 GRÜN) steht
oben. Die abgekoppelten Läufe zählen **nicht** als Beleg.

**Konfidenz:** Bestätigt (ausgeführt, Zähler + Kommandos oben). **Abgrenzung:** dies ist eine
unabhängige lokale Reproduktion der sechs Ebenen; die **GitHub-Actions-CI** wurde in diesem Gate
**nicht** neu angestoßen (sie fährt beim Push). Keine Quelländerung durch dieses Gate — reine
Verifikation; `git status` war vor und nach dem Lauf sauber.
