# VERBESSERUNGEN — Tiefenprüfung 2026-07-26

Jede Verbesserung mit **benennbarem Zweck**. Keine Kosmetik, keine spekulative Flexibilität,
kein „Best Practice" ohne konkreten Nutzen für dieses Projekt.
Zurückgestelltes steht mit **Grund** hier — nicht stillschweigend fallengelassen.

---

## Umgesetzt

| # | Änderung | Zweck | Aufwand / Risiko |
|---|---|---|---|
| V-1 | **Eine einzige Zeitzonen-Quelle** — neue Domänenklasse `Wm.Domain.Common.WmZone` mit `LocalDate(DateTimeOffset)` und `Today()`; `WmTime` (Infrastruktur) delegiert nur noch dorthin. | Vorher existierten zwei Tagesbegriffe nebeneinander (UTC-Tag vs. Berliner Tag) und wurden miteinander verglichen — Ursache von P-01. Jetzt kann die Frage „auf welchen Tag fällt dieser Zeitpunkt?" nur noch **eine** Antwort haben. | klein / gering — reine Umleitung, durch 2 neue Tests abgesichert |
| V-2 | **Zeitzonen-Regel liegt in der Domäne, nicht im Adapter.** | „Ein Tag ist ein Berliner Kalendertag" ist eine Fachregel eines deutschen Handwerksbetriebs, keine technische Einstellung. In der Domäne kann auch `WeeklyDigest`/`TechnicianWorkload` sie nutzen — vorher ging das nicht, weil `Wm.Domain` bewusst keine Projektreferenzen hat. | klein / gering |
| V-3 | **Rollengrenze beim Kunden-Voll-Export** (`office`), passend zum bereits vorhandenen `office`-Gate am Import. | Beseitigt eine Inkonsistenz, die niemand bewusst entschieden hatte, und begrenzt den Massen-Abfluss personenbezogener Daten auf die Rolle, die ihn fachlich braucht. | klein / gering — Gegenprobe-Test stellt sicher, dass Techniker die Kundenliste weiter lesen |
| V-4 | **Eigenes Rate-Limit für den ICS-Feed** (`RateLimiting:FeedIpPermitLimit`, Standard 60/min je IP) in einer **getrennten** Partition. | Schließt die letzte unbegrenzte anonyme Last-Fläche, ohne dass ein pollender Kalender-Client das Auth-Kontingent derselben IP aufbraucht. | klein / gering |
| V-5 | **Mahnung rechnet auf der offenen Forderung** statt auf dem Bruttobetrag. | Behebt P-08 (falscher Geldbetrag an die Kundschaft) und macht den Mahnpfad zur selben Wahrheit wie die Offene-Posten-Liste. | klein / **hoch wirksam** |
| V-6 | **Mahnschranke „nichts offen ⇒ keine Mahnung"**. | Behebt P-09 (Mahnkette und Gebühren auf einer 0-€-Rechnung) an der Wurzel, ohne die bewusst getestete Semantik von `IsFullyPaid` anzutasten. | klein / gering |
| V-7 | **Vertragsstatus „Ausgelaufen" wird beim Abrechnungsende gesetzt**, plus defensiver Filter `EndOn == null \|\| EndOn >= heute` in der MRR/ARR-Abfrage. | Ohne das wuchs die zentrale Umsatzkennzahl mit jedem auslaufenden Vertrag dauerhaft falsch nach oben. Der doppelte Schutz fängt auch Verträge, die nie abgerechnet wurden (stillstehender Job). | klein / gering |
| V-8 | **`startOn` beim Aktivieren auf ein Fenster begrenzt** (heute − 90 Tage bis heute + 365 Tage). | Verhindert, dass eine Fehleingabe über Nächte hinweg dutzende rückdatierte Rechnungen erzeugt (P-11). Übliche Rückdatierung um Tage/Wochen bleibt möglich. | klein / gering |
| V-9 | **Passwort-Reset widerruft alle Sitzungen des Nutzers** (in derselben Transaktion). | Der Reset ist der Standardreflex auf eine Kontoübernahme — er war wirkungslos, weil der Refresh-Token (30 Tage) weiterlief. | klein / **hoch wirksam** |
| V-10 | **Audit-Eintrag beim Passwort-Reset** (`user.password_reset`). | War die einzige der drei Benutzer-Mutationen ohne Protokolleintrag — ausgerechnet die sicherheitsrelevanteste. | klein / gering |
| V-11 | **Migration 050 stellt die Audit-Ausnahme aus 007 wieder her** und korrigiert die falsche Begründung aus 049. | Nimmt eine selbst verursachte Regression zurück und verhindert, dass der irreführende Kommentar künftige Arbeit fehlleitet. | klein / gering — rein additiv |
| V-12 | **Eindeutige Beschriftung des Leerzustands-Knopfes** auf der Rechnungsseite („Erste Rechnung anlegen"). | Zwei Knöpfe mit identischem Namen sind für Screenreader mehrdeutig **und** hatten einen E2E-Test unbemerkt zerbrochen. Behebt beides, ohne den Test aufzuweichen. | klein / gering |

---

## Zurückgestellt — mit Grund

| # | Vorschlag | Warum jetzt NICHT | Empfehlung |
|---|---|---|---|
| Z-1 | **Idempotente Vertragsabrechnung** (`invoice.source_contract_id` + `billed_period_start`, `UNIQUE` je Periode) | **Datenmodell-Änderung** und damit laut Auftrag eine Richtungsentscheidung. Eine reine `FOR UPDATE`-Sperre würde nur das Zeitfenster verkleinern, nicht die Idempotenz herstellen — das wäre Scheinsicherheit. | **Wichtigste offene Entscheidung.** Siehe P-10. |
| Z-2 | **Pessimistische Sperre beim Rechnungs-Statuswechsel** | Ein Nebenläufigkeitsfix ohne reproduzierenden Test ist wertlos — man weiß hinterher nicht, ob er wirkt. Einen echten Rennen-Test aufzusetzen (parallele Requests, deterministisch) sprengt den Rahmen dieser Prüfung. | Zusammen mit Z-1 als eigenes Arbeitspaket, mit Rennen-Test zuerst. |
| Z-3 | **`IsFullyPaid` auf `total <= 0 \|\| paid >= total` ändern** (Vorschlag aus der Fehlersuche) | `backend/tests/Wm.Tests/InvoiceTests.cs:102` prüft **ausdrücklich** `IsFullyPaid(0,0) == false` mit der Begründung „nichts zu zahlen ⇒ nicht bezahlt". Das ist eine bewusste, dokumentierte Entscheidung — sie im Vorbeigehen umzudrehen hätte einen bestehenden Test gebrochen. Der eigentliche Schaden (Mahnkette) ist über V-6 behoben. | Nur ändern, wenn die 0-€-Rechnung fachlich neu bewertet wird. Rest: sie steht mit 0,00 € in den offenen Posten. |
| Z-4 | **Anlagen-Löschen auf `office` heben** | Echte Richtungsentscheidung: Techniker löschen Anlagen heute **offline** (eigene Outbox). Ein `office`-Gate würde diesen Feldarbeits-Fluss brechen. ADR-0014 nennt als Feldarbeit nur „anlegen/ändern" — die Absicht ist also uneindeutig. | Entscheiden: Darf der Außendienst Anlagen löschen? Falls ja, mindestens Audit-Eintrag ergänzen. |
| Z-5 | **Ablauf + Widerruf für den Umtermin-Token** | Ändert das Format eines Tokens, der bereits in versendeten E-Mails steht — alte Links würden ungültig. Das ist eine bewusste Umstellung mit Übergangsfrist, kein Nebenbei-Fix. | Format `{taskId}.{expUnix}.{sig}` mit Übergangszeit, in der beide Formate gelten. |
| Z-6 | **Empfängerprüfung beim Beleg-Mailversand** | Hängt an der Produktfrage, ob die **offene Selbstregistrierung** bestehen bleibt. Solange jeder eine Org anlegen und den Testmodus selbst abschalten kann, ist die Empfängerprüfung nur eine von zwei nötigen Maßnahmen. | Erst Selbstregistrierung entscheiden (Einladung? Mail-Verifikation?), dann beides zusammen. |
| Z-7 | **Startfehler statt Stillstand bei fehlender `ConnectionStrings:Migrator`** | Ändert das Startverhalten in Produktion. In dieser Umgebung nicht real testbar (die Compose-Dateien setzen die Variable korrekt), und ein falsch gesetzter Guard würde den Start blockieren. | Klein und wertvoll, aber mit echtem Deploy-Test. Zusätzlich alarmieren, wenn 0 Organisationen gefunden werden. |
| Z-8 | **Rollen-Gate auf den Frontend-Routen + 404-Seite** | Rein kosmetisch für die Sicherheit (das Backend hält dicht) — ich wollte keine UI-Umbauten in einen Prüflauf mischen, dessen Schwerpunkt Korrektheit ist. | Als eigenes kleines UI-Paket, zusammen mit der 404-Seite. |
| Z-9 | **~12 fehlende Fremdschlüssel-Indizes** | **Performance nur mit Messgrund** — laut Auftrag. Bei der Betriebsgröße (ein Handwerksbetrieb) ist heute nichts messbar langsam. Indizes ohne Messung sind Ballast. | Nachziehen, wenn die erste Auswertung spürbar träge wird oder die Datenmenge wächst. |
| Z-10 | **Toten Frontend-Code entfernen** (`myUnreadCount`, `updateAsset`) | `setPassword` bekommt gerade eine UI (siehe P-05), die anderen beiden sind Kandidaten — aber Löschen ohne Not ist keine Verbesserung, und `myUnreadCount` ist die Vorarbeit für ein sinnvolles Techniker-Badge. | Entweder benutzen (Badge) oder mit Begründung entfernen. |
| Z-11 | **`material.stock >= 0` als CHECK-Constraint** | Bewusste Fachentscheidung: Abgänge sind **ohne** Negativ-Sperre erlaubt, weil Material real verbraucht wurde und Zählfehler per Korrektur ausgeglichen werden. Ein DB-Constraint würde diesen Fluss brechen. | Nicht umsetzen. Absicht ist dokumentiert. |
| Z-12 | **`/health/ready` hinter Auth** | Würde den Betriebsnutzen der Readiness-Probe zerstören (Container-Orchestrierung muss sie unauthentifiziert erreichen). Der Informationsgehalt ist minimal. | Nicht umsetzen. Als Restrisiko dokumentiert (P-04). |
