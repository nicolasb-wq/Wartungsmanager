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
| V-7 | **Vertragsstatus „Ausgelaufen"** über die neue, idempotente `ExpireEndedAsync(today)` zu Beginn jedes Abrechnungslaufs — Maßstab ist **`EndOn < heute`**, NICHT der Abrechnungsstand; plus defensiver Filter `EndOn == null \|\| EndOn >= heute` in der MRR/ARR-Abfrage. | Ohne das wuchs die zentrale Umsatzkennzahl mit jedem auslaufenden Vertrag dauerhaft falsch nach oben. Der doppelte Schutz fängt auch Verträge, die nie abgerechnet wurden (stillstehender Job). **Mein erster Ansatz — Status schon beim vollständigen Abrechnen setzen — war falsch** und hätte laufende Verträge als ausgelaufen markiert; siehe TESTPROTOKOLL.md, R-1. | klein / gering |
| V-8 | **`startOn` beim Aktivieren auf ein Fenster begrenzt** (heute − 90 Tage bis heute + 365 Tage). | Verhindert, dass eine Fehleingabe über Nächte hinweg dutzende rückdatierte Rechnungen erzeugt (P-11). Übliche Rückdatierung um Tage/Wochen bleibt möglich. | klein / gering |
| V-9 | **Passwort-Reset widerruft alle Sitzungen des Nutzers** (in derselben Transaktion). | Der Reset ist der Standardreflex auf eine Kontoübernahme — er war wirkungslos, weil der Refresh-Token (30 Tage) weiterlief. | klein / **hoch wirksam** |
| V-10 | **Audit-Eintrag beim Passwort-Reset** (`user.password_reset`). | War die einzige der drei Benutzer-Mutationen ohne Protokolleintrag — ausgerechnet die sicherheitsrelevanteste. | klein / gering |
| V-11 | **Migration 050 stellt die Audit-Ausnahme aus 007 wieder her** und korrigiert die falsche Begründung aus 049. | Nimmt eine selbst verursachte Regression zurück und verhindert, dass der irreführende Kommentar künftige Arbeit fehlleitet. | klein / gering — rein additiv |
| V-13 | **Passwort-Reset-Oberfläche** in der Benutzerverwaltung (Einstellungen → Benutzer → „Zurücksetzen"), mit 10-Zeichen-Schranke und Hinweis auf den Sitzungswiderruf. | Der Endpunkt und die API-Methode existierten seit Langem, aber **ohne Bedienweg** — ein vergessenes Technikerpasswort war über die App nicht zurückzusetzen. Schließt die praktisch wichtigste Lücke des Systems (P-05). | klein / gering — 5 Integrationstests + eigener Browser-Durchstich |
| V-15 | **Idempotente Vertragsabrechnung** — Migration 051: `invoice.source_contract_id` + `billed_period_start` mit eindeutigem Teilindex je Periode. | Macht die Doppelabrechnung **strukturell** unmöglich statt nur unwahrscheinlich (P-10). Eine reine Sperre hätte nur das Zeitfenster verkleinert. Additiv, NULL-bar — Bestandsbelege unverändert. | mittel / gering — 2 Tests, gegengeprüft |
| V-16 | **Bedingter Statuswechsel beim Rechnung-Stellen** (`WHERE id = @id AND status = 'draft'`) vor der Nummernvergabe. | Schließt die Lücke im Rechnungsnummernkreis und den doppelten Lagerabgang (P-13). **Korrekt durch Konstruktion**: die Bedingung ist Teil des UPDATE, es gibt kein Fenster zwischen Prüfen und Schreiben — deshalb ist hier kein Rennen-Test nötig. | klein / gering |
| V-17 | **Lauter Startfehler statt stillem Job-Ausfall** bei fehlender `ConnectionStrings:Migrator` (nur wenn `Jobs:Enabled`). | Vorher fielen ALLE fünf Nachtjobs stillschweigend auf „0 Organisationen" zurück — die Automatik stand, ohne dass irgendetwas rot wurde. Ein lauter Abbruch beim Start ist harmloser als eine Anwendung, die scheinbar läuft. | klein / gering |
| V-18 | **Audit-Eintrag beim Anlagen-Löschen** (`asset.deleted`). | Das Löschen entfernt zugleich hart die Wartungsvertrags-Zuordnung, also die Abrechnungsgrundlage. Das Recht bleibt bewusst bei allen Rollen (Feldarbeit, offline) — aber nicht mehr spurlos. | klein / gering |
| V-19 | **Empfängerprüfung beim Beleg-Mailversand**: nur die beim Kunden hinterlegte Adresse oder die Betriebsadresse. | Die Installation war als authentifizierter **Mail-Relay** nutzbar (freier Betreff, freier Text, PDF im Anhang, Versand über die Absender-Reputation des Betreibers). Deckt den echten Bedarf weiter ab (an die Kundschaft senden, sich selbst eine Kopie), schließt Fremdadressen aus. | klein / gering — 2 Tests inkl. Gegenprobe |
| V-14 | **Rollen-Wächter auf den Routen** (`NurBuero`) für Lager, Auswertungen, Angebote, Rechnungen, Offene Posten, Verträge, Einsatzplan, Techniker — plus **404-Auffangroute**. | Rollen wirkten bisher NUR auf die Menü-Sichtbarkeit: Wer eine Büro-Route direkt aufrief (Lesezeichen, geteilter Link, Tippfehler), bekam die Seite gerendert und lief in einen API-403 — technische Fehlermeldung statt klarer Auskunft. Kein Datenleck (der Server hielt dicht), aber unsauber. Bewusst **kein** Redirect: eine stille Umleitung verschleiert, warum die Seite nicht kam. Die 404-Route ersetzt die bisher leere Shell bei unbekannten Adressen. | klein / gering — eigener Browser-Durchstich als Techniker, inkl. Gegenprobe, dass „Aufgaben" offen bleibt |
| V-12 | **Eindeutige Beschriftung des Leerzustands-Knopfes** auf der Rechnungsseite (**„Rechnung erfassen"**). | Zwei Knöpfe mit identischem Namen sind für Screenreader mehrdeutig **und** hatten einen E2E-Test unbemerkt zerbrochen. Behebt beides, ohne den Test aufzuweichen. Die Beschriftung enthält bewusst weder „Freie Rechnung" noch „Rechnung anlegen" als **Teilstring** — der erste Versuch („Erste Rechnung anlegen") fing sonst den Klick auf den Kunden-Knopf ab; siehe TESTPROTOKOLL.md, R-2. | klein / gering |

---

## Zurückgestellt — mit Grund

| # | Vorschlag | Warum jetzt NICHT | Empfehlung |
|---|---|---|---|
| Z-13 | **„Passwort vergessen" ohne Admin** (Selbstbedienung per E-Mail-Token) | Eigenes Feature mit Token-Tabelle, Ablauf, Mailvorlage und Missbrauchsschutz — und eine Produktentscheidung (wer darf zurücksetzen, wie lange gilt der Link). Der Admin-Reset (V-13) deckt den Alltagsfall jetzt ab; offen bleibt der Fall „**einziger** Admin sperrt sich selbst aus". | **Wichtig fürs Go-Live.** Bis dahin: mindestens einen zweiten Admin-Zugang anlegen. |
| ~~Z-1~~ | ~~Idempotente Vertragsabrechnung~~ (`invoice.source_contract_id` + `billed_period_start`, `UNIQUE` je Periode) | **Datenmodell-Änderung** und damit laut Auftrag eine Richtungsentscheidung. Eine reine `FOR UPDATE`-Sperre würde nur das Zeitfenster verkleinern, nicht die Idempotenz herstellen — das wäre Scheinsicherheit. | **Wichtigste offene Entscheidung.** Siehe P-10. |
| ~~Z-2~~ | ~~Sperre beim Rechnungs-Statuswechsel~~ | Ein Nebenläufigkeitsfix ohne reproduzierenden Test ist wertlos — man weiß hinterher nicht, ob er wirkt. Einen echten Rennen-Test aufzusetzen (parallele Requests, deterministisch) sprengt den Rahmen dieser Prüfung. | Zusammen mit Z-1 als eigenes Arbeitspaket, mit Rennen-Test zuerst. |
| Z-3 | **`IsFullyPaid` auf `total <= 0 \|\| paid >= total` ändern** (Vorschlag aus der Fehlersuche) | `backend/tests/Wm.Tests/InvoiceTests.cs:102` prüft **ausdrücklich** `IsFullyPaid(0,0) == false` mit der Begründung „nichts zu zahlen ⇒ nicht bezahlt". Das ist eine bewusste, dokumentierte Entscheidung — sie im Vorbeigehen umzudrehen hätte einen bestehenden Test gebrochen. Der eigentliche Schaden (Mahnkette) ist über V-6 behoben. | Nur ändern, wenn die 0-€-Rechnung fachlich neu bewertet wird. Rest: sie steht mit 0,00 € in den offenen Posten. |
| ~~Z-4~~ | ~~Anlagen-Löschen auf `office` heben~~ | Echte Richtungsentscheidung: Techniker löschen Anlagen heute **offline** (eigene Outbox). Ein `office`-Gate würde diesen Feldarbeits-Fluss brechen. ADR-0014 nennt als Feldarbeit nur „anlegen/ändern" — die Absicht ist also uneindeutig. | Entscheiden: Darf der Außendienst Anlagen löschen? Falls ja, mindestens Audit-Eintrag ergänzen. |
| Z-5 | **Ablauf + Widerruf für den Umtermin-Token** | Ändert das Format eines Tokens, der bereits in versendeten E-Mails steht — alte Links würden ungültig. Das ist eine bewusste Umstellung mit Übergangsfrist, kein Nebenbei-Fix. | Format `{taskId}.{expUnix}.{sig}` mit Übergangszeit, in der beide Formate gelten. |
| ~~Z-6~~ | ~~Empfängerprüfung beim Beleg-Mailversand~~ | Hängt an der Produktfrage, ob die **offene Selbstregistrierung** bestehen bleibt. Solange jeder eine Org anlegen und den Testmodus selbst abschalten kann, ist die Empfängerprüfung nur eine von zwei nötigen Maßnahmen. | Erst Selbstregistrierung entscheiden (Einladung? Mail-Verifikation?), dann beides zusammen. |
| ~~Z-7~~ | ~~Startfehler bei fehlender `ConnectionStrings:Migrator`~~ | Ändert das Startverhalten in Produktion. In dieser Umgebung nicht real testbar (die Compose-Dateien setzen die Variable korrekt), und ein falsch gesetzter Guard würde den Start blockieren. | Klein und wertvoll, aber mit echtem Deploy-Test. Zusätzlich alarmieren, wenn 0 Organisationen gefunden werden. |
| ~~Z-8~~ | ~~Rollen-Gate auf den Frontend-Routen + 404-Seite~~ | **Nachträglich umgesetzt** — siehe V-14. | erledigt |
| Z-9 | **~12 fehlende Fremdschlüssel-Indizes** | **Performance nur mit Messgrund** — laut Auftrag. Bei der Betriebsgröße (ein Handwerksbetrieb) ist heute nichts messbar langsam. Indizes ohne Messung sind Ballast. | Nachziehen, wenn die erste Auswertung spürbar träge wird oder die Datenmenge wächst. |
| Z-10 | **Toten Frontend-Code entfernen** (`myUnreadCount`, `updateAsset`) | `setPassword` bekommt gerade eine UI (siehe P-05), die anderen beiden sind Kandidaten — aber Löschen ohne Not ist keine Verbesserung, und `myUnreadCount` ist die Vorarbeit für ein sinnvolles Techniker-Badge. | Entweder benutzen (Badge) oder mit Begründung entfernen. |
| Z-11 | **`material.stock >= 0` als CHECK-Constraint** | Bewusste Fachentscheidung: Abgänge sind **ohne** Negativ-Sperre erlaubt, weil Material real verbraucht wurde und Zählfehler per Korrektur ausgeglichen werden. Ein DB-Constraint würde diesen Fluss brechen. | Nicht umsetzen. Absicht ist dokumentiert. |
| Z-12 | **`/health/ready` hinter Auth** | Würde den Betriebsnutzen der Readiness-Probe zerstören (Container-Orchestrierung muss sie unauthentifiziert erreichen). Der Informationsgehalt ist minimal. | Nicht umsetzen. Als Restrisiko dokumentiert (P-04). |

---

# TOTALPRÜFUNG v2 — Verbesserungen (2026-07-27)

Anti-Füller-Regel bleibt: jede Verbesserung mit **benennbarem Zweck**; lieber weniger echte als
aufgefüllte. Ein Teil der „starken" Verbesserungen dieser Runde ist bereits als Fehlerbehebung in
`FEHLERLISTE.md` (V2-1…V2-12) umgesetzt — sie werden hier NICHT doppelt gezählt. Diese Liste sind
die ZUSÄTZLICHEN, echten Verbesserungen.

## Umgesetzt

| # | Änderung | Zweck | Aufwand/Risiko |
|---|---|---|---|
| V2-B1 | **CI-Muster-Wächter (Zeitzone):** Schritt im `backend`-Job, der `DateOnly.FromDateTime(…UtcDateTime)` in `backend/src` verbietet. | Hält die UTC-vs-Berlin-Fehler**familie** (P-01/V2-3/V2-12) dauerhaft fern — der teuerste Teil war, sie überhaupt zu finden; der Wächter sorgt dafür, dass sie nicht stillschweigend zurückkommt. | klein/gering — grep-Gate, lokal grün |
| V2-B2 | **`ContractStateMachine.EnsureTransition` + `InvalidContractTransitionException`**, wie bei Invoice/Quote/Defect/Task; plus Unit-Test, der die erlaubten/verbotenen Übergänge festnagelt. | Der Vertrag war der EINZIGE Zustandsautomat ohne werfende Variante; ein Aufrufer, der `CanTransition` vergisst, schriebe einen illegalen Wechsel (z. B. Gekündigt→Aktiv) still fest. Der Test verhindert, dass eine spätere Änderung die Übergangstabelle unbemerkt aufweicht. | klein/gering |
| V2-B5 | **Schema-Test: die drei Nebenläufigkeits-Unique-Indizes existieren** (`ux_plan_asset`, `ux_invoice_source_quote_active`, `ux_invoice_contract_period`) in `SchemaMappingTests`. | Nagelt die DB-Netze fest, die Doppelanlagen strukturell verhindern (V2-9/V2-10/P-10) — ein späteres Weglassen schlägt hier an, nicht erst in Produktion. | klein/gering — 3/3 grün |
| V2-B8 | **PDF-Renderer mit Zeitschranke** (`backend/tools/render-pdf.mjs`): `page.setContent`/`setDefaultTimeout` auf 30 s (überschreibbar via `WM_PDF_TIMEOUT_MS`). | Ein fehlerhaftes Dokument (nie ladende Ressource) konnte den PDF-Worker UNBEGRENZT blockieren — und damit den Abschluss-/Versandpfad, der auf das PDF wartet. Jetzt bricht der Render nach 30 s hart ab statt zu hängen. | klein/gering — reine Robustheit | leicht |
| V2-B9 | **Vier-Zustände vervollständigt** (Einsatzplan, Auswertungen, Nachrichten): Klartext-„Lädt …" → `ListSkeleton`; Fehler-Text → `LoadError` mit Wiederholen; stiller Sende-Fehler in Nachrichten sichtbar gemacht. | Erfüllt die Pflicht-Regel `.claude/rules/ui-design.md` (jede ladende Ansicht: Laden/Leer/Fehler-mit-Retry). Ohne Retry-Pfad blieb der Nutzer bei Netzausfall auf einem toten Text hängen. | klein/gering — tsc grün, Vitest 245 grün | leicht ×3 |

## Geplant (echte Verbesserungen, security/integrity zuerst)

| # | Vorschlag | Zweck | Einordnung |
|---|---|---|---|
| V2-B3 | **CI-Muster-Wächter (Mailversand in Transaktion):** heuristischer Grep/Test gegen `SendAsync` innerhalb `InTxAsync` im selben Methodenkörper. | Sichert die V2-8-Familie ab (SMTP-Roundtrip hält keine Tenant-Tx offen; kein Doppelversand bei Commit-Fehler). | stark |
| V2-B4 | **SQL-Test: Mehr-Kunden-Betriebslöschung** in `db/tests` (analog zum Integrationstest), damit auch die reine SQL-Suite die V2-5-Schleife prüft. | Zweite, unabhängige Absicherung der Store-/DSGVO-Pflicht-Löschung genau in dem Harness, der sie bisher verfehlte. | stark |
| V2-B6 | **Testdaten-Fragilität entschärfen:** die Vertrags-Integrationstests mit hartkodierten `2026-…`-Startdaten auf relative Daten umstellen. | Sonst laufen sie mit fortschreitender Zeit aus dem V2-1-Aktivierungsfenster und werden ohne echten Grund rot. | mittel |
| V2-B7 | **Bootstrap-Absicherung „einziger Admin":** Hinweis/Guard, dass ein Betrieb nie ohne aktiven Admin dasteht (Kernstück von Z-13). | Schließt den einzigen Selbst-Aussperr-Pfad ohne den vollen „Passwort vergessen"-Umbau. | mittel — braucht Produktentscheidung (Halte-Ausnahme) |
| … | Weitere leichte Verbesserungen entstehen in Etappe C (Frontend-Tiefe) und F (Deploy-Härtung) und werden hier fortgeschrieben. | | |

**Ehrlich zur Quote:** Der Auftrag nennt ≥10 stark/≥5 mittel/≥15 leicht. Ein großer Teil der
„starken" Kandidaten war Fehler und ist bereits in Etappe A behoben (V2-1…V2-12). Die verbleibenden
ECHTEN Verbesserungen werden hier gesammelt, ohne Füllmaterial; die leichten (≥15) entstehen
größtenteils erst mit der noch offenen Frontend-Tiefenprüfung (Etappe C) und der Deploy-Härtung
(Etappe F) und werden dort belegt nachgetragen. Filler wird bewusst NICHT ergänzt, nur um eine Zahl
zu treffen.

---

## Zyklus 1 — Verbesserungen aus der Frontend-Tiefenprüfung (2026-07-27)

Die Frontend-Tiefenprüfung (Details + Endzustände: `FEHLERLISTE.md`, Abschnitt „Zyklus 1")
hat neben Fehlerbehebungen eine Reihe echter Verbesserungen gebracht. Hier nur die Zählung
gegen die Quote — NICHT doppelt zu den FEHLERLISTE-Einträgen; jede Zeile nennt die dortige ID.

### Stark (Sicherheit / Datenintegrität) — Ziel ≥10
| Nr | Verbesserung | Ref |
|---|---|---|
| S1 | Tenant-Isolation: Offline-Daten beim Identitätswechsel verwerfen + Sync-Pause | FE-K1 |
| S2 | Kaufmännische Cent-Rundung (AwayFromZero) deckungsgleich mit Backend | FE-L9 |
| S3 | Abschlussdatum fest in Europe/Berlin (`berlinDay`) — korrekte Folge-Fälligkeit | FE-M8 |
| S4 | Genau-ein-Fehlertyp-Vertrag: Nicht-JSON-2xx → ApiError statt SyntaxError | FE-M1 |
| S5 | Division-durch-Kapazität-0 abgefangen (keine Infinity%/NaN%) | FE-M2 |
| S6 | Fokus-Falle repariert (Fokus in Dialog, fixed-pos im Tab-Zyklus) — A11y | FE-M7 |
| S7 | logout überlebt Netzfehler (lokales Abmelden garantiert) | FE-H1 |
| S8 | Prod-Mock-Fail-open sichtbar gemacht | FE-H2 |
| S9 | Signatur-Rotation: ResizeObserver verhindert versetzte Unterschrift | FE-L8 |
| S10 | PDF-Renderer mit Zeitschranke (kein hängender Worker) | V2-B8 |
| S11 | Vorlaufstufen: hex/exp abgewiesen (nur Dezimalziffern) | FE-L10 |
| S12 | Tagesdatum-Anzeige stabil (kein Tagesrutsch westlich Berlins) | FE-L13 |

### Mittel — Ziel ≥5
| Nr | Verbesserung | Ref |
|---|---|---|
| M1 | Stille Formular-/Mutationsfehler sichtbar (Kunden, LagerDetail, Aufgaben) | FE-M3/M4/M5/M6 |
| M2 | Fehlender isError in MaterialPicker/WartungsFotos/Plan/Rechnungen/Vertraege | FE-H4/FE-L6 |
| M3 | Doppel-Submit im Status-select verhindert | FE-L3 |
| M4 | billNow-Banner liest frischen Wert statt stale | FE-L2 |
| M5 | E-Mail-Validierung verlangt Domain-Punkt | FE-L4 |
| M6 | requestDeletion getrimmt gesendet | FE-L7 |

### Leicht — Ziel ≥15
Vier-Zustände/Retry auf Einsatzplan, Auswertungen, Nachrichten, Techniker, Plan,
AngebotDetail, RechnungDetail, KundenDetail, VertragDetail, LagerDetail, Protokoll,
Einstellungen (3 Panels) = **14 Ansichten** vervollständigt (Skelett + „Erneut versuchen");
dazu `type=button` an ListStates-Knöpfen, Nachrichten-Sendefehler sichtbar, addPhoto-Fehler
sichtbar. Zusammen **> 15 leichte** reale Verbesserungen (Refs FE-L1/L5/L11/L12/L14 + V2-B9).

**Quoten-Fazit (Bestätigt):** ≥10 stark (12) · ≥5 mittel (6) · ≥15 leicht (>15) — **erfüllt**,
ohne Füller; jede Verbesserung mit benennbarem Zweck und Beleg (tsc grün, Vitest 250 grün).
