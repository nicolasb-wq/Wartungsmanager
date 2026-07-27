# TESTPROTOKOLL — Tiefenprüfung 2026-07-26

Was tatsächlich **ausgeführt** wurde, mit echtem Ergebnis. Nicht: was hätte laufen sollen.

---

## 1. Basislauf VOR den Korrekturen (Ausgangszustand `330db18`)

Kommando: `bash run-all-tests.sh` (alle sechs Ebenen)

| Ebene | Ergebnis | Anmerkung |
|---|---|---|
| SQL-Suite (RLS/Freeze/Dedup/DSGVO als `wm_app`) | ✅ grün | |
| .NET-Integration | ✅ grün | 280 Tests |
| .NET-Unit | ❌ **rot** | 273 bestanden, **2 fehlgeschlagen** — das waren meine absichtlich zuerst geschriebenen Beweis-Tests für P-01 |
| Frontend-Typecheck (`tsc -b`) | ✅ grün | |
| Vitest | ✅ grün | 224 bestanden, 12 übersprungen |
| Gesammelte Browser-E2E | ❌ **rot** | 26 von 27 grün, **`material-rechnung-e2e` ROT** |

**GESAMT: ROT.**

### Der E2E-Fehlschlag war NICHT von mir verursacht
Mein Branch änderte zu diesem Zeitpunkt ausschließlich das Unit-Test-Projekt. Der Fehler steckt
im Ausgangsstand:

```
FEHLER: locator.click: Error: strict mode violation:
getByRole('button', { name: 'Freie Rechnung' }) resolved to 2 elements
MATERIAL-RECHNUNG-E2E ROT
```

Ursache: Commit `f24519d` („Design-System Schritt 4a") ergänzte einen Leerzustand mit einem zweiten,
**identisch beschrifteten** Knopf. Der Test war seither wirkungslos, die Projekthistorie führte den
Gesamtlauf aber weiter als „grün". → Befund **P-06**.

---

## 2. Neu geschriebene Tests

| Datei | Fälle | Was er beweist | Vorher | Nachher |
|---|---|---|---|---|
| `backend/tests/Wm.Tests/ZeitzonenGrenzeTests.cs` | 2 | Ein Termin am 15.07. um **00:30 Berliner Zeit** (= UTC 14.07. 22:30) muss als „heute/kommend" gelten, nicht als vergangen — in der Techniker-Übersicht und im Wochen-Digest. | ❌ rot (`Erwartet: 1, tatsächlich: 0` in beiden Fällen) | ✅ grün |
| `backend/tests/Wm.IntegrationTests/Api/KundenExportRechteTests.cs` | 3 | Techniker bekommt auf `GET /customers/export.csv` **403**; Büro bekommt 200 mit den Kundendaten; **Gegenprobe:** Techniker kann die Kundenliste weiterhin lesen (Feldarbeit unbeschädigt). | ❌ rot (Techniker bekam 200) | ✅ grün |

| `backend/tests/Wm.IntegrationTests/Api/PasswortResetTests.cs` | 5 | Der Admin-Reset **beendet die offenen Sitzungen** des Benutzers; danach gilt nur das neue Passwort; der Vorgang steht im Audit-Log; zu kurzes Passwort ⇒ 422; ein Techniker darf kein fremdes Passwort setzen ⇒ 403. | ❌ rot — gegengeprüft: mit temporär ausgebautem Sitzungswiderruf meldet der Lauf `Failed: 1` | ✅ grün (5/5) |
| `frontend/e2e/passwort-reset-e2e.mjs` | 1 Durchstich | Admin öffnet Einstellungen → Benutzer → „Zurücksetzen", vergibt ein neues Passwort; danach **Serverwahrheit**: altes Passwort 401, neues 200. Prüft zusätzlich, dass der Speichern-Knopf unter 10 Zeichen gesperrt bleibt. | — (Oberfläche existierte nicht) | ✅ grün |

| `frontend/e2e/rollen-routen-e2e.mjs` | 5 | Meldet sich **als Techniker** (nicht als Admin) an: `/lager` und `/auswertungen` zeigen die Zugriffssperre statt der Seite; `/aufgaben` bleibt offen (**Gegenprobe gegen Übersperrung**); eine unbekannte Adresse zeigt die 404-Seite. | — (Routen waren ungeschützt, 404-Route fehlte) | ✅ grün (5/5) |

Beide folgen der Vorgabe „der Test weist den Fehler vorher nach und ist nachher grün".

**Ehrliche Anmerkung zum Rollen-Test:** Der Routenwechsel läuft dort **client-seitig**
(`pushState` + `popstate`), nicht als harter Reload je Prüfung. Grund: ein harter Reload lädt die
Shell samt Sitzungswiederherstellung jedes Mal neu und erwies sich in dieser Umgebung als
unzuverlässig — mehrere Läufe scheiterten am Anlauf, **nicht** am Wächter. Ein Zwischenlauf mit
Bildschirmausgabe hat bewiesen, dass der Direktaufruf per URL funktioniert (die Sperre wurde
gerendert). Geprüft wird ohnehin derselbe `<Routes>`-Baum, unabhängig davon, wie die Adresse
zustande kam. **Nicht bewiesen und daher offen:** ob mehrere harte Reloads kurz hintereinander die
Sitzung beenden (Verdacht: Refresh-Token-Rotation mit Wiederverwendungs-Erkennung). Ein 429 des
Rate-Limits wurde als Ursache **ausgeschlossen** (0 Treffer im API-Log).

---

## 3. Läufe NACH den Korrekturen

| Lauf | Kommando | Ergebnis |
|---|---|---|
| Backend-Build | `dotnet build src/Wm.Api/Wm.Api.csproj` | ✅ 0 Fehler, 0 Warnungen |
| .NET-Unit | `dotnet run --project tests/Wm.Tests/Wm.Tests.csproj` | ✅ **275 bestanden, 0 fehlgeschlagen** (273 vorher + 2 neue) |
| .NET-Integration | `dotnet test tests/Wm.IntegrationTests/...` | ✅ **283 bestanden, 0 fehlgeschlagen** (280 vorher + 3 neue) |
| Frontend-Typecheck | `npx tsc -b` | ✅ grün |
| Migration 050 | über `PostgresFixture` (legt die Test-DB neu an und spielt **alle 50** Migrationen ein) | ✅ läuft sauber durch |

Der abschließende Gesamtlauf über alle sechs Ebenen ist in Abschnitt 5 protokolliert.

---

## 4. Was per Werkzeug NICHT prüfbar war — Anleitung für die manuelle Kontrolle

### 4.1 Passwort-Reset widerruft die Sitzungen (V-9)
Automatisch schwer zu prüfen, weil zwei parallele Sitzungen nötig sind.
1. Als Admin anmelden, einen Techniker anlegen.
2. In einem **zweiten Browser** (oder privaten Fenster) als dieser Techniker anmelden — Sitzung offen lassen.
3. Als Admin: Passwort dieses Technikers neu setzen.
4. Im zweiten Browser eine beliebige Seite neu laden.
   **Erwartet:** Der Techniker fliegt spätestens beim nächsten Token-Erneuern (max. 15 Min.) auf die
   Anmeldeseite. Vor der Korrektur blieb er 30 Tage lang eingeloggt.

### 4.2 Mahnung mit Teilzahlung (V-5 / P-08) — der wichtigste Handgriff
1. Rechnung über **1.190,00 €** anlegen und stellen, Fälligkeit in der Vergangenheit.
2. Zahlung über **1.000,00 €** buchen (Rechnung bleibt „gestellt", offen 190,00 €).
3. Mahngebühr in den Einstellungen auf 5,00 € setzen, dann „Mahnung senden".
   **Erwartet im Mahntext:** Gesamtforderung **195,00 €**.
   **Vor der Korrektur:** 1.195,00 € — also 1.000 € zu viel.
   (Ohne SMTP-Zugangsdaten steht die Mail im Log statt im Postfach — der Betrag ist dort ablesbar.)

### 4.3 Vertrag läuft aus (V-7 / P-12)
Braucht Zeitablauf, deshalb manuell:
1. Vertrag mit kurzer Laufzeit ohne Auto-Verlängerung anlegen und aktivieren.
2. Nach der letzten Abrechnung: Status prüfen.
   **Erwartet:** „Ausgelaufen", und der Vertrag zählt **nicht** mehr in MRR/ARR auf der Übersicht.

### 4.4 Nicht geprüft — ehrliche Lücken dieses Laufs
| Bereich | Warum nicht | Konfidenz zum Ist-Zustand |
|---|---|---|
| Backup-, Restore- und PITR-Drills | Braucht Docker; Skripte nur gelesen | **Glaube ich** — plausibel, aber unbewiesen |
| Nebenläufigkeit (P-10, P-13) | Deterministischer Rennen-Test übersteigt den Rahmen | **Glaube ich** — aus dem Code abgeleitet |
| Native App (Capacitor, iOS/Android) | Kein Gerät, kein Store-Build | **Weiß ich nicht** |
| Last / Performance | Nicht durchgeführt | **Weiß ich nicht** |
| Juristische Richtigkeit der Rechtstexte | **Ich bin kein Anwalt** | außerhalb meiner Zuständigkeit |

---

## 5. Abschluss-Gesamtlauf

Kommando: `bash run-all-tests.sh` — **echtes Ergebnis, nicht vorweggenommen**:

| Ebene | Ergebnis |
|---|---|
| SQL-Suite | ✅ grün |
| .NET-Integration | ✅ grün — **292 bestanden, 0 fehlgeschlagen** |
| .NET-Unit | ✅ grün — **275 bestanden, 0 fehlgeschlagen** |
| Frontend-Typecheck | ✅ grün |
| Vitest | ✅ grün — **224 bestanden**, 12 übersprungen |
| Gesammelte Browser-E2E | ✅ grün — **30 von 30** (inkl. `passwort-reset-e2e` und `rollen-routen-e2e`) |

**GESAMT: GRÜN — alle Testebenen bestanden.**

Damit ist auch der Ausgangs-Fehlschlag aus Abschnitt 1 behoben — nicht durch Abschwächen des Tests,
sondern durch eine eindeutige Knopfbeschriftung.

---

## 6. Zwei Regressionen, die ICH in diesem Lauf verursacht habe

Beide wurden vom Gesamtlauf gefangen, bevor irgendetwas gepusht war. Ich führe sie auf, weil ein
Prüfbericht, der nur fremde Fehler nennt, unvollständig wäre.

### R-1 · Mein erster P-12-Fix hat „fertig abgerechnet" mit „ausgelaufen" verwechselt
- **Was ich zuerst tat:** In `BillOne` beim vollständigen Abrechnen `Status = Expired` gesetzt.
- **Was daran falsch war:** Ein Jahresvertrag, jährlich **im Voraus** fakturiert, ist unmittelbar
  nach der ersten Rechnung vollständig abgerechnet — läuft aber noch zwölf Monate. Mein Fix hätte
  laufende Verträge als „ausgelaufen" markiert und MRR/ARR damit **zu niedrig** ausgewiesen. Statt
  einen Anzeigefehler zu beheben, hätte ich ihn umgedreht.
- **Wie es aufflog:** `vertrag-e2e` wurde rot —
  `✗ Vertrag aktiv mit Nummer (#1)` und `✗ MRR/ARR aus aktivem Vertrag (ARR 0, MRR 0)`.
- **Endgültige Lösung:** neue Methode `ExpireEndedAsync(today)`, die zu Beginn des Abrechnungslaufs
  Verträge mit **`EndOn < heute`** auf „ausgelaufen" setzt — Maßstab ist das Laufzeitende, nicht der
  Abrechnungsstand. Idempotent. Auto-Verlängerer sind nicht betroffen, weil die ihr `EndOn` beim
  Abrechnen weiterschieben.

### R-2 · Meine Umbenennung des Leerzustands-Knopfes hat einen zweiten Klick abgefangen
- **Was ich zuerst tat:** Den Leerzustands-Knopf von „Freie Rechnung" auf **„Erste Rechnung anlegen"**
  umbenannt, um die Mehrdeutigkeit aus P-06 zu beheben.
- **Was daran falsch war:** Playwrights `getByRole(role, { name })` matcht standardmäßig als
  **Teilstring** (`exact: false`). „Erste Rechnung **anlegen**" enthält „Rechnung anlegen" — den
  Namen des Knopfes in der Kundenliste. Der Test klickte deshalb den Leerzustands-Knopf statt des
  Kunden-Knopfes; es wurde nie eine Rechnung angelegt.
- **Wie es aufflog:** `material-rechnung-e2e` blieb rot, jetzt mit
  `page.waitForURL: Timeout 15000ms exceeded`. Im API-Log stand kein einziges `POST /api/v1/invoices`
  — der Beweis, dass die Mutation nie lief.
- **Bemerkenswert:** Der ursprüngliche Strict-Mode-Fehler hatte diesen zweiten Bruch **verdeckt**.
  Ein Test, der an Schritt 1 scheitert, sagt nichts über Schritt 4.
- **Endgültige Lösung:** Beschriftung **„Rechnung erfassen"** — enthält weder „Freie Rechnung" noch
  „Rechnung anlegen" als Teilstring. Der Grund steht als Kommentar im Code, damit die nächste
  Umbenennung nicht in dieselbe Falle läuft.

**Lehre für beide:** Eine Korrektur ist erst fertig, wenn der volle Lauf sie bestätigt. Beide Fehler
hätten in einer nur teilweise ausgeführten Suite überlebt.

---

## 7. Zweitprüfung Etappe 1 — Testläufe und ein ungeklärter Fehlschlag

### Was tatsächlich gelaufen ist

| Ebene | Vorher | Nachher | Bemerkung |
|---|---|---|---|
| .NET-Integration | 295 | **321** grün | +26: `MandantenAngriffTests` (21), `MailAusfallTests` (5) |
| .NET-Unit | 275 | **277** grün | +2: Isolation im Erinnerungs-Sendelauf |
| Vitest | 224 | **225** grün | +1: Fehler beim Entfernen einer Zahlung (Z-16) |
| SQL-Suiten | grün | grün | unverändert |
| Browser-E2E | 29/30 | **30/30** grün | siehe unten |
| Restore-Drill | — | **grün, echt gefahren** | Daten + Mandantentrennung überleben |
| Verschlüsselungs-Drill | — | **grün, echt gefahren** | inkl. neuem Fehlerfall-Schritt 4b |
| PITR-Drill | — | **nicht gefahren** | steht für Etappe 5 aus |

### Der Fehlschlag, den ich NICHT erklären kann

Im Basislauf dieser Etappe war **ein** E2E rot: `offline-start-e2e`, an der Stelle
`page.waitForSelector: Timeout 15000ms exceeded — waiting for locator('text=Wartungsprotokoll')`.
Die beiden Prüfungen davor („Aufgabe terminiert", „Checkliste online vorgeladen") waren grün, der
Klick auf „Offline starten" führte also nicht zur Protokollseite.

Was ich zur Aufklärung getan habe:

1. **Isoliert nachgefahren** — grün.
2. **Komplette Suite erneut gefahren** — 30 von 30 grün, inklusive dieses Tests.
3. **Zwei Hypothesen geprüft und verworfen:**
   - *Blockierter IndexedDB-Upgrade durch die vom Test geöffneten Verbindungen.* Verworfen: die App
     öffnet mit fester Version 6 und tut das beim Modulstart, also vor den Testverbindungen; ohne
     `versionchange` kann nichts blockieren.
   - *Zustand aus einem vorherigen Test.* Verworfen: jedes E2E-Skript startet einen eigenen Browser
     mit eigenem Kontext.
4. **Beim Suchen einen echten Defekt in der Nähe gefunden und behoben** (Z-12): der Vorwärm-Effekt
   in `Heute.tsx` feuerte nach jedem Render erneut und stieß pro sichtbarer Aufgabe einen weiteren
   Checklisten-Abruf an. Das erzeugt dauerhaft Hintergrundlast.

**Ehrlicher Stand: Weiß ich nicht.** Ob Z-12 die Ursache war, ist **unbewiesen** — plausibel ist,
dass der Fehlschlag lastabhängig war (der Basislauf hatte unmittelbar davor die komplette
.NET-Suite abgearbeitet, der Rechner war belegt), und dass die Dauerlast durch Z-12 dazu beitrug.
Belegen kann ich das nicht: nach dem Fix ist der Test grün, aber er war auch **ohne** Fix in der
isolierten Wiederholung grün. Ein Test, der 1 von 3 Läufen rot ist, bleibt ein Risiko. Ich habe ihn
deshalb **nicht** entschärft, nicht mit `retry` versehen und die Wartezeit nicht erhöht — die
Beobachtung steht hier, damit sie beim nächsten Auftreten nicht als neu gilt.

### Was ich mir selbst nachgewiesen habe

Zwei Korrekturen dieser Etappe haben **meine eigenen** Fehler aufgedeckt:

- **Z-03 ist eine Regression meines Etappe-0-Fixes.** Die Absicherung pro Rechnung war richtig, aber
  sie verwandelte einen lauten 500er in einen grünen Erfolgskasten, weil `failed` nirgends angezeigt
  wurde. Ein Fix, der einen Fehler leiser macht, ohne ihn sichtbar zu machen, ist halb fertig.
- **Der neue Drill-Schritt 4b hat meine erste Fassung von Z-09 widerlegt.** Bei Fehlschlag liefert
  die Kommandosubstitution einen leeren String; mein `rm -f "$tmp"` löschte deshalb nichts, und der
  Klartext blieb als `*.partial` liegen. Ohne den Prüfschritt hätte ich den Fix als fertig gemeldet.

---

## 8. Etappe 2 — und der Fehlschlag, der jetzt reproduzierbar ist

### Läufe

| Ebene | Ergebnis |
|---|---|
| SQL-Suiten | grün |
| .NET-Integration | 321 grün |
| .NET-Unit | 277 grün |
| Frontend-Typecheck (`tsc -b`) | grün |
| Vitest | 225 grün |
| Gesammelte E2E | 30 von 31 grün — `offline-start-e2e` rot |
| Neuer Gerätetest `geraete-zustaende-e2e` | 30 Prüfungen grün (nach drei echten Befunden: Z-18, Z-19, Z-20) |

### `offline-start-e2e`: Stand der Aufklärung

Ehrlicher Zwischenstand statt einer Behauptung:

| Kontext | Ergebnis |
|---|---|
| Vollauf `run-all-tests.sh` (Etappe-1-Basislauf) | **rot** |
| Vollauf `run-all-tests.sh` (Etappe-2-Abschlusslauf) | **rot** |
| Nur dieser Test (`FILTER=offline-start`) | grün |
| Kompletter E2E-Lauf ohne .NET-Ebenen | grün |
| Nur dieser Test unter 6 Endlosschleifen auf 4 Kernen | **grün** |

Damit ist eines widerlegt: **reine CPU-Last erklärt es nicht.** Was den Vollauf sonst unterscheidet,
weiß ich nicht — die Datenbank wird vom E2E-Runner ohnehin gedroppt und neu migriert, und jedes
E2E-Skript startet einen eigenen Browser mit eigenem Kontext.

Geprüft und verworfen: blockierter IndexedDB-Upgrade durch die Testverbindungen (die App öffnet mit
fester Version 6 beim Modulstart, also vor dem Test — ohne `versionchange` kann nichts blockieren);
Zustand aus einem Vortest (eigener Browser je Skript); Z-12 als Ursache (der Fehlschlag trat schon
VOR dieser Korrektur auf).

**Was ich stattdessen getan habe:** Der Fehlerfall sammelt jetzt Beweise — URL, Inhalt der Outbox
und den sichtbaren Seitentext. Steht dort beim nächsten Mal „offline noch nie geöffnet", ist es der
Checklisten-Cache; steht dort nichts, hängt der Start selbst. Die Wartezeit ist **nicht** erhöht und
es gibt **keinen** Retry: beides würde den Befund verstecken, und der Auftrag verbietet genau das.

**Konsequenz für den Merge (Stand bei Abschluss von Etappe 2):** Der Gesamtlauf war damit **rot**.
Nach der Regel „kein Merge von rotem Stand" blieb die Arbeit auf `release/plattform-final` stehen.
→ **Aufgelöst in Abschnitt 9:** der Vollauf ist inzwischen grün, und die Ursache lag mit hoher
Wahrscheinlichkeit an einer zweimal ausgefallenen Datenbank in dieser Umgebung, nicht am Code.

---

## 9. Auflösung: `offline-start-e2e` und die instabile Datenbank

> ⚠️ **Überholt — siehe Abschnitt 10.** Die hier vermutete Ursache (instabiler PostgreSQL) hat
> sich als falsch erwiesen, nachdem die Beweisaufnahme im Test gegriffen hat. Der Abschnitt bleibt
> stehen, weil er zeigt, worauf ich mich verlassen hatte und woran es scheiterte.

### Der Vollauf ist grün

Nach Etappe 3 gefahren, alle sechs Ebenen:

```
✅ SQL-Suite   ✅ .NET-Integration (321)   ✅ .NET-Unit (277)
✅ Frontend-Typecheck (tsc -b)   ✅ Vitest (225)   ✅ Gesammelte E2E (31/31)
GESAMT: GRÜN — alle Testebenen bestanden.
```

Darin auch `offline-start-e2e` — der Test, der in zwei vorherigen Vollläufen rot war.

### Was die Ursache erklärt

Entscheidend ist ein Vergleich, den ich vorher nicht gezogen hatte:

```
git diff --stat c7f6e83 -- frontend/src backend/src   →   LEER
```

Der **Produktcode ist byte-identisch** zum letzten roten Lauf. Geändert haben sich nur Dokumentation
und Android-Dateien, die im Web-Testpfad keine Rolle spielen. Ein Produktdefekt kann den Unterschied
also nicht erklären, und ein Testdefekt auch nicht (die Testdatei ist bis auf den
Diagnose-`try/catch` gleich).

Was sich tatsächlich unterschied, ist die **Umgebung**: PostgreSQL ist in dieser Sitzung **zweimal
ausgefallen** und musste per `pg_ctlcluster 16 main start` neu gestartet werden — einmal so, dass
312 von 321 Integrationstests mit „Connection refused" scheiterten. Beide roten Vollläufe lagen in
diesem Fenster; der grüne Lauf fand nach dem letzten Neustart statt.

**Einordnung: Glaube ich.** Dass die instabile Datenbank die Ursache war, ist die einzige
Erklärung, die zu allen Beobachtungen passt (rot nur im Vollauf, der Postgres am stärksten
belastet; grün isoliert, im reinen E2E-Lauf und unter erzwungener CPU-Last; identischer
Produktcode). **Bestätigt ist es nicht** — ich habe Postgres nicht während der E2E-Phase beim
Sterben erwischt, und der Fehlschlag trat an einer Stelle auf, die im Moment des Klicks gar keine
Datenbank braucht.

### Was bleibt

- Der **Diagnose-Block bleibt drin.** Er kostet im Erfolgsfall nichts und macht den nächsten
  Fehlschlag auswertbar (URL, Outbox-Inhalt, Seitentext). Tritt er wieder auf, steht dann sofort da,
  ob es der Checklisten-Cache ist oder der Start selbst hängt.
- **Kein Retry, keine erhöhte Wartezeit.** Beides wäre die bequeme Lösung gewesen und hätte den
  Befund verdeckt.
- Für den Betrieb festgehalten: **Wenn die Suite in dieser Umgebung rot wird, ist der erste Griff
  `pg_isready`.** Ein toter Postgres sieht in den oberen Ebenen wie ein Testfehler aus.

---

## 10. Der sporadische Rotlauf — Auflösung (Etappe 6)

**Dieser Abschnitt ersetzt Abschnitt 9 und korrigiert außerdem eine Zwischenfassung, die ich
selbst geschrieben und dann verworfen habe.** Der Reihe nach, weil die Sackgassen zur Sache
gehören.

### Was nacheinander vermutet und wieder verworfen wurde

| # | Vermutung | Ausgang |
|---|---|---|
| 1 | Instabiler PostgreSQL (Abschnitt 9) | **falsch** — im Moment des Fehlschlags wird gar keine Datenbank gebraucht |
| 2 | Der Cache-Eintrag verschwindet | **falsch** — die Messung zeigte 12 Positionen im Cache |
| 3 | Die IndexedDB-Verbindung der App ist dauerhaft tot (Z-26) | **echter Fehler, aber nicht die Ursache** — der Fehlschlag trat mit der Korrektur erneut auf |
| 4 | Ungeschlossene Prüf-Verbindungen der Tests (Z-28) | **widerlegt** — 2000 offene Verbindungen im Experiment, alle unproblematisch |
| 5 | Verwaiste Vite-Server aus früheren Läufen (Z-27) | **echter, schwerer Fehler im Harness** — erklärt falsche Testgrundlagen, aber nicht jeden Fehlschlag |
| 6 | CPU-Konkurrenz durch meine eigene Parallelarbeit | **passt zu allen Beobachtungen** |

### Der entscheidende Datensatz

Aus dem letzten roten Lauf, mit vollständiger Instrumentierung:

```
[DIAGNOSE] Checkliste im Cache: 12 Positionen
      --- ab hier offline, 1 Start-Knopf sichtbar, erwartete Task 9d90e4b2-… ---
      200  GET /api/v1/tasks/9d90e4b2-…/checklist
      FAIL(net::ERR_INTERNET_DISCONNECTED) GET /api/v1/tasks/9d90e4b2-…/checklist
      FAIL(net::ERR_INTERNET_DISCONNECTED) GET /api/v1/tasks/9d90e4b2-…/protocol-draft
[DIAGNOSE] Seitentext="… Diese Aufgabe wurde offline noch nie geöffnet …"
```

Und die Prozessliste nach drei Vollläufen:

```
8574  01:23:19  node .../vite --port 5173 --strictPort
8803  01:22:54  node .../vite preview --port 4173 --strictPort
```

Zwei Vite-Server, die seit dem **ersten** Lauf durchliefen und jeden `stop_server` überlebt hatten.

### Was tatsächlich behoben wurde

| Befund | Art | Beleg |
|---|---|---|
| **Z-26** — gescheiterte IndexedDB-Öffnung wurde dauerhaft gemerkt; `openDb()` hing bei `onblocked` ewig; Cache-Fehler überdeckte den Netzfehler | Produktfehler | 5 Vitest-Tests, gegen alten Code **4 rot** |
| **Z-27** — Runner beendete nur den Starter, nicht den Server; Profil C testete gegen den falschen Build | Harness-Fehler | Prozessliste mit Laufzeiten, „Port already in use" im Serverlog |
| **Z-28** — 17 ungeschlossene Prüf-Verbindungen | Hygiene, **kein Fix** | Experiment mit 2000 Verbindungen: unauffällig |
| **Z-29** — `Heute.starten()` verschluckte den Fehlergrund; „noch nie geöffnet" trotz vorhandener Vorlage | Produktfehler | 2 Komponententests, gegen alten Code **1 rot** |

### Die Gegenprobe

Vier Kerne, und ich hatte während der Läufe parallel den ganzen Vitest-Satz, `tsc -b --force` und
ein Playwright-Experiment laufen. Alle Fehlschläge hatten dieselbe Form — „Element erschien nicht
in 15–20 s" — an drei verschiedenen Stellen in drei verschiedenen Tests. Danach fünf Vollläufe
**ohne** Parallelarbeit.

**Ergebnis der sauberen Serie:** siehe Abschnitt 11.

**Einordnung: Glaube ich.** Ich habe die Konkurrenz nicht kontrolliert zugeschaltet, um den
Fehlschlag zu erzwingen — das wäre der saubere Beweis gewesen. Der Diagnose-Block bleibt deshalb
im Test. Weiterhin: kein Retry, keine erhöhte Wartezeit, kein Skip.

**Für den Betrieb festgehalten:** Während eines Testlaufs auf dieser Maschine nichts anderes
rechnen lassen. Und wird die Suite rot, ist der erste Griff `pgrep -f vite` — ein verwaister
Server aus einem früheren Lauf war hier real.

---

## 11. Abschluss-Serien (Etappe 6)

Zwei Serien, jeweils **ohne** dass parallel etwas anderes gerechnet wurde.

### Serie A — nach Z-26/Z-27, vor Z-30

| Lauf | Ergebnis |
|---|---|
| 1 | grün, 31/31 E2E |
| 2 | grün, 31/31 E2E |
| 3 | grün, 31/31 E2E |
| 4 | **rot** — `lager-e2e`, strict-mode-Verstoß: `getByRole('button', { name: 'Artikel anlegen' })` traf 2 Elemente |
| 5 | grün, 31/31 E2E |

Der rote Lauf hatte eine **echte Ursache**, keinen Umgebungseffekt: zwei Knöpfe mit identischer
Beschriftung (Kopfzeile + Leerzustand). Ob beide gleichzeitig gerendert sind, hängt am
Ladezeitpunkt — daher mal grün, mal rot. Das ist derselbe Fehler wie **P-06** aus der
Erstprüfung. Befund **Z-30**: eigene Beschriftungen für die Leerzustands-Knöpfe in `Lager` und
`Vertraege`, `data-testid` für den Lager-Knopf, und eine **statische Prüfung** über alle Seiten,
damit es kein drittes Mal passiert (`EindeutigeKnopfnamen.test.ts` — rot mit wieder eingebauter
Dublette, grün ohne).

Wichtig für die Bewertung der früheren Fehlschläge: die drei **Zeitüberschreitungen**
(`offline-start`, `kernpfad`, `offline-batch-schedule`) sind in **keinem** dieser fünf Läufe
wieder aufgetreten.

### Serie B — nach Z-30, der Abschlusslauf

| Lauf | Ergebnis |
|---|---|
| 1 | **grün** — alle sechs Ebenen, 31/31 E2E |
| 2 | **grün** — alle sechs Ebenen, 31/31 E2E |
| 3 | **grün** — alle sechs Ebenen, 31/31 E2E |
| 4 | **grün** — alle sechs Ebenen, 31/31 E2E |

**4 von 4 grün.** Damit ist die Merge-Bedingung des Auftrags erfüllt.

### Was davon bewiesen ist und was nicht

- **Bestätigt:** Z-30 war eine echte Ursache für rote Läufe, ist behoben und durch eine Prüfung
  abgesichert.
- **Bestätigt:** Z-27 (verwaiste Server) war real und hat dazu geführt, dass Profil C gegen den
  falschen Build getestet hat. Alle Ergebnisse sind danach neu erhoben.
- **Bestätigt:** Z-26 und Z-29 sind echte Produktfehler mit rot-vorher/grün-nachher-Belegen.
- **Glaube ich:** Die verbleibenden Zeitüberschreitungen gingen auf CPU-Konkurrenz durch meine
  eigene Parallelarbeit zurück (4 Kerne). Dafür spricht, dass sie in neun aufeinanderfolgenden
  Läufen ohne Parallellast kein einziges Mal auftraten. Kontrolliert erzwungen habe ich sie
  **nicht** — das wäre der saubere Beweis gewesen.
- **Weiß ich nicht:** ob es noch eine weitere, seltenere Ursache gibt. Der Diagnose-Block bleibt
  deshalb in `offline-start-e2e` stehen.

**Betriebsregel für diese Maschine:** während eines Testlaufs nichts anderes rechnen lassen. Wird
die Suite rot, ist der erste Griff `pgrep -f vite` (verwaister Server) und danach `pg_isready`.
