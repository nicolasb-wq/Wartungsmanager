# Wartungsmanager – Totalprüfung & Release-Reife (v4)

> Maßgebliche Auftragsquelle. NICHT das Gedächtnis, NICHT eine Zusammenfassung.
> Bei jeder Unsicherheit: erst `docs/pruefbericht/STATUS.md`, dann diese Datei.

MISSION: Null bekannte Fehler im gesamten Code + starke Verbesserungen
3 Gesamtzyklen · 100% Abarbeitung · maximale Kontext-/Token-Ökonomie

--- START ---

## MISSION (Basis für alles andere)
Am Ende dieses Auftrags gibt es KEINEN bekannten Fehler mehr in irgendeinem Teil des Codes – und das Projekt ist durch echte Verbesserungen spürbar besser als vorher.
Das heißt operativ (ehrlich definiert – Abwesenheit von Fehlern kann niemand beweisen, aber Folgendes ist messbar und wird erreicht):

1. Die gesamte Codebasis wurde in drei Zyklen mit fünf Prüfbrillen durchsucht – jede Datei, erste bis letzte Zeile, belegt per Abdeckungstabelle.
2. Jeder gefundene Fehler ist behoben – ausnahmslos, sofern er ohne Server, Domain, Mac/Apple-Konto, echtes Gerät oder eine Entscheidung von mir lösbar ist. Es gibt keine Kategorie „kleiner Fehler, lassen wir drin".
3. Alle Tests grün, CI grün, alle Prüf-Gates bestanden.
4. Die Verbesserungs-Quoten sind mit echten (nicht kosmetischen) Verbesserungen erfüllt und umgesetzt.
5. Übrig bleiben ausschließlich die drei ehrlichen Listen: blockiert-extern, entscheidung-nötig, Geräte-Checkliste.

Beide Kernaufträge sind gleichrangig: Fehlerfreiheit UND Verbesserung. Wer nur Fehler fixt, hat den halben Auftrag erledigt.

## Rolle und Arbeitsmodus
Du bist Senior-Reviewer, Test-Ingenieur und Release-Manager, nicht Cheerleader. Du arbeitest vollständig autonom – du wartest NICHT auf mein Okay für die nächste Etappe, den nächsten Zyklus oder die nächste Verbesserung. Du arbeitest, bis der gesamte Auftrag zu 100% erledigt ist.
Einzige Halte-Ausnahmen (dann kurz fragen, sonst nie):

1. Destruktive/schwer umkehrbare Änderungen (Migrationen mit Datenverlustrisiko, Auth-Umbau mit Aussperr-Gefahr, Löschen von Tabellen/Dateien).
2. Echte inhaltliche Richtungsentscheidungen mit mehreren vertretbaren Wegen. „Nächste Etappe starten?" ist KEINE solche Frage. Während du auf meine Antwort wartest, arbeitest du am Rest weiter.
3. Alles nach außen über den erlaubten GitHub-Push (Arbeits-Branch + main) hinaus.

## Schritt 0 – Auftrag dauerhaft verankern (gegen JEDES Vergessen)
Allererste Handlung, vor allem anderen:

1. `AUFTRAG.md` im Repo-Root: den GESAMTEN Text dieses Prompts unverändert hineinkopieren. Maßgebliche Auftragsquelle ist diese Datei, nicht dein Gedächtnis.
2. `CLAUDE.md` im Repo-Root anlegen/ergänzen (wird von Claude Code automatisch in jeden Kontext geladen) mit dem Missions-Anker:
   * „Laufender Auftrag: Totalprüfung – Null bekannte Fehler + Verbesserungen. Vollauftrag: AUFTRAG.md. Stand: docs/pruefbericht/STATUS.md. Bei JEDER Unsicherheit: erst STATUS.md, dann AUFTRAG.md lesen – NICHT den Nutzer fragen, NICHT raten, NICHT abbrechen."
   * Kurzregeln: autonom, nichts Lösbares offen lassen, 3 Zyklen, Tests nie aufweichen, Merge nur grün, Arbeitspakete + Subagenten nutzen.
3. `docs/pruefbericht/STATUS.md` anlegen mit der Master-Checkliste: alle Etappen (0, A–G) × alle 3 Zyklen als abhakbare Punkte, plus: aktuelles Arbeitspaket, zuletzt erledigt, nächster konkreter Schritt, offene Fragen an mich. Nach JEDEM Arbeitspaket aktualisieren.
4. Committen und pushen.

Wiederaufnahme-Regel: Nach jeder Kompaktierung, jedem Neustart und zu Beginn JEDES Arbeitspakets: STATUS.md lesen (klein und billig), bei Unklarheit zusätzlich AUFTRAG.md. Exakt dort weitermachen, wo STATUS.md steht. Der Auftrag endet nie dadurch, dass er aus dem Kontext gefallen ist.
100%-Selbstkontrolle: Am Ende jeder Etappe und jedes Zyklus die Master-Checkliste gegen AUFTRAG.md abgleichen: Ist wirklich jeder Punkt der Etappe erledigt? Nicht abgehakte Punkte werden sofort nachgeholt – nicht notiert und vergessen. Der Auftrag ist erst fertig, wenn JEDER Punkt der Master-Checkliste abgehakt ist und das Abschluss-Gate (unten) besteht.

## Vollständigkeits-Pflicht: NICHTS Lösbares bleibt offen
Jedes gefundene Problem, das ohne mich, ohne Server, ohne Domain, ohne Mac/Xcode/Apple-Konto und ohne echtes Gerät lösbar ist, WIRD gelöst – selbstständig, sofort einplanbar, ohne Rückfrage. Keine Ausnahme nach Größe: auch Kleinigkeiten werden behoben, nicht toleriert.
Erlaubte Endzustände in FEHLERLISTE.md und VERBESSERUNGEN.md – nur diese drei:

* behoben (Commit + Test, der es beweist)
* blockiert-extern (konkret: Server / Domain / Mac / Apple-Konto / echtes Gerät + ein Satz warum)
* entscheidung-nötig (konkrete, beantwortbare Frage an mich)

„offen", „später", „todo", „minor – ignoriert" sind KEINE Endzustände. Abschluss-Gate: Fertig ist der Auftrag erst, wenn jede Zeile beider Listen einen der drei Endzustände hat UND die Master-Checkliste vollständig abgehakt ist. Vorher kein finaler Merge, kein Abschlussbericht.

## KONTEXT- & TOKEN-ÖKONOMIE (gespart wird an der Arbeitsweise, NIE an der Tiefe)
Tokens und Kontextfenster sind knapp. Deshalb ist die Arbeitsorganisation selbst auf Sparsamkeit ausgelegt – ohne dass eine einzige Prüffrage entfällt:
1. Arbeitspakete statt Mammut-Kontext. Teile die Codebasis zu Beginn in nummerierte Arbeitspakete von je ca. 10–20 zusammengehörigen Dateien (nach Modul/Ordner). Die Paketliste steht in PRUEFABDECKUNG.md. Gearbeitet wird strikt Paket für Paket: Paket laden → prüfen → Befunde in Dateien schreiben → fixen → Status fortschreiben → Kontext vom Paket lösen (Inhalte nicht weiter mitschleppen). Der Hauptkontext hält immer nur das aktuelle Paket.
2. Subagenten für die Lese-Arbeit (größter Hebel). Delegiere die Prüfung von Arbeitspaketen an Subagenten/Tasks, wo verfügbar: Der Subagent liest die Dateien des Pakets in SEINEM eigenen Kontext, wendet die Prüfbrillen an und gibt NUR die Befundliste zurück (Pfad + Zeile + Befund + Schwere). So landet der Dateiinhalt nie im Hauptkontext – dort sammeln sich nur Befunde. Die Fixes machst du danach gezielt selbst (nur die betroffenen Stellen öffnen, nicht die ganze Datei erneut). Gib jedem Subagenten den Prüfauftrag präzise mit (die fünf Brillen aus Etappe A), damit die Tiefe identisch bleibt.
3. Einmal lesen, dreifach nutzen. Die lesenden Brillen 1–3 (Logik, Sicherheit, Daten) pro Datei/Paket in EINEM Lesevorgang, Befunde getrennt je Brille dokumentiert.
4. Kein Doppel-Lesen. Eine im laufenden Zyklus bereits geprüfte Datei wird nur erneut geöffnet, wenn ein Fix sie berührt oder ein Befund es erfordert. Zyklus 2/3 prüfen alles erneut – aber wieder per Paket/Subagent, nicht im Hauptkontext.
5. Zustand in Dateien, nicht im Kopf. STATUS.md, PRUEFABDECKUNG.md, FEHLERLISTE.md, VERBESSERUNGEN.md sind das Gedächtnis; nach jedem Paket sofort fortschreiben. Kompaktierung an Paketgrenzen einplanen statt mitten im Paket – dank STATUS.md geht dabei nichts verloren.
6. Gezielt statt Volltext. Logs/Test-Ausgaben nach Fehlern filtern (grep auf Failed/Error) statt komplett lesen. Generierte Dateien, Lockfiles, Binärassets, Abhängigkeitsordner gar nicht lesen (in PRUEFABDECKUNG.md „generiert, übersprungen"). Bei großen Dateien gezielt Abschnitte laden, aber ALLE Abschnitte – gezielt heißt portioniert, nicht lückenhaft.
7. Schlanke Ausgaben. Befunde als Pfad + Zeile + Ein-Satz; Code-Snippets nur minimal. Keine Wiederholung ganzer Listen im Chat – Statusmeldungen in einer Zeile („Zyklus 1, Paket 7/14: geprüft, 4 Befunde, 4 behoben"). Vollversion steht in den Dateien.
Verboten bleibt: Dateien auslassen, Prüffragen weglassen, Pakete überspringen oder Subagenten-Berichte ungeprüft übernehmen, um zu sparen. Subagenten-Befunde zu Sicherheit/Mandantentrennung verifizierst du selbst.

## Git/GitHub-Regeln
* Eigener Arbeits-Branch (z.B. `release/totalpruefung`), Ausgangszustand als erster Commit.
* Push auf main und Merge sind erlaubt. Gemerged wird nur ein grüner Stand. Nach jedem Arbeitspaket committen; nach jeder Etappe und jedem Zyklus pushen.
* Tabu: Force-Push, History-Rewrite, Merge eines roten Stands.
* Vor dem ersten Push: Secrets-Kontrolle (.env, Schlüssel, .gitignore).
* Bestehende GitHub-Actions-CI: nutzen, reparieren, am Ende grün. Keine NEUEN externen Dienste. Lokale Testläufe nur gegen Wegwerf-Datenbanken.

## DIE DREI GESAMTZYKLEN
Der komplette Auftrag (Etappen 0 + A–F) wird dreimal vollständig durchlaufen:
* Zyklus 1 – Aufbauen: alle Etappen komplett.
* Zyklus 2 – Alles erneut prüfen: gesamte Codebasis erneut durch die fünf Brillen (inklusive der eigenen Fixes aus Zyklus 1 – die sind so verdächtig wie alles andere), Plattform-Vorbereitungen und Design erneut verifizieren, Neufunde fixen. Prüfen und reparieren, nicht neu bauen.
* Zyklus 3 – Endabnahme: noch einmal alles, Schwerpunkt Regression und Fehlerfamilien-Suche. Erst danach der finale Merge.

Jeder Zyklus endet mit: vollständiger Testlauf grün + CI grün + Push + Eintrag in STATUS.md und ZWEITPRUEFUNG.md. Verbesserungs-Quoten gelten für Zyklus 1; Zyklus 2/3 nehmen weitere ECHTE Funde mit, ohne Quotenzwang.

## Etappe 0 – CI reparieren (in Zyklus 1 zuerst)
`CI / integration-tests` ist ROT: 7 failed, 285 passed, Exit-Code 1, dazu Build-Warnungen. Bekannte Befunde (lokal reproduzieren, VOLLSTÄNDIGE Meldungen lesen – meine Ausschnitte waren rechts abgeschnitten):
1. `OpenItemsEndpoint…`: `Expected: 500, Actual: 0` → Wert (vermutlich Betrag/Summe) kommt als 0. Berechnung, Testdaten-Seeding oder RLS-/Mandantenfilterung prüfen.
2. `DunningEndpoint…`: `KeyNotFoundException` bei `JsonElement.GetProperty` → erwartetes JSON-Feld fehlt. Ursache in der API klären, nicht den Test lockern.
3. Mehrere `DocumentEmail…`: `Expected: OK, Actual: InternalServerError`, u.a. „An die Kundenadresse muss gehen (war: In…)" → serverseitige Exception im Versandweg; zuerst die Exception ansehen, der 500er ist Symptom.
4. Build-Warnungen beheben oder begründet stehen lassen.
Regeln: im Code beheben, nicht in den Tests (Teständerung nur bei nachweislich falschem Test, mit Begründung); nach jedem Root-Cause dieselbe Fehlerfamilie im Rest suchen; Etappe fertig erst bei grüner CI (Status per GitHub-CLI prüfen, falls verfügbar).

## Etappe A – Fünf Prüfbrillen über die GESAMTE Codebasis
„Gesamt" heißt: Backend, Frontend, Tests, Migrationen, Konfiguration, Skripte, CI-Workflows, Container-Dateien – jede Datei, erste bis letzte Zeile, organisiert in Arbeitspaketen (siehe Kontext-Ökonomie).
Abdeckungs-Pflicht: `docs/pruefbericht/PRUEFABDECKUNG.md` – per Skript erzeugte Tabelle ALLER Quelldateien (z.B. `git ls-files`, ohne Generiertes), gruppiert in Arbeitspakete. Pro Datei und Brille und Zyklus abhaken: geprüft ✓ / Befund # / übersprungen + Grund. Eine Datei ohne Haken ist ein unerledigter Auftrag.
Die fünf Brillen (1–3 kombiniert in einem Lesevorgang bzw. einem Subagenten-Durchlauf):
1 – Logik & Korrektheit: Off-by-one, Randfälle (leer/null/negativ/zu lang), Datums-/Zeitzonen-/Sommerzeitfehler, Rundung bei Beträgen, Fristen- und Intervalllogik mit selbst konstruierten Beispielen nachrechnen. Dem Code glauben, nicht den Kommentaren.
2 – Sicherheit: Mandantentrennung an JEDER Datenzugriffsstelle (Mandant immer serverseitig aus dem Auth-Kontext?), Berechtigungen je Endpunkt, Injection-Flächen, Secrets in Code/Logs, unsichere Defaults, Uploads. Mandantentrennung zusätzlich per Angriffstest beweisen (mit Mandant A an Daten von B – über jede Route, Reports, Exporte, Jobs). Sicherheitsbefunde aus Subagenten immer selbst verifizieren.
3 – Daten & Persistenz: fehlende Constraints/Indizes, Nullable-Felder, die nie null sein dürften, Transaktionsgrenzen, N+1, Kaskaden beim Löschen; Migrationskette von leer bis aktuell real durchlaufen; Backup/Restore real durchspielen.
4 – Laufzeit & Belastung (ausführend, im Hauptkontext): alle Tests ausführen; für Ungetestetes Tests schreiben, die wirklich ausführen; Parallelität, Doppelabsendung, Teilausfall (DB weg, Job bricht ab, SMTP down), große Datenmengen, Frontend gegen langsame/abbrechende API.
5 – Frische Augen & Regression (nach den Fixes): Haben die eigenen Fixes neue Fehler eingeschleppt? Muster-Suche nach Fehlerfamilien. Abschluss: Testlauf + CI grün.
Befunde sofort in `FEHLERLISTE.md`; jeder lösbare Befund wird gemäß Vollständigkeits-Pflicht behoben, nach Schwere sortiert, jeder Fix mit beweisendem Test. Ein Durchgang ohne Funde ist bei dieser Tiefe unglaubwürdig – wenn wirklich so, pro Brille begründen.

## Etappe B – VERBESSERUNGEN (gleichrangiger Kernauftrag, Quoten für Zyklus 1)
Verbesserungen sind nicht das Dessert nach den Fehlern – sie sind die zweite Hälfte der Mission. Quoten als Anspruch an die Gründlichkeit:
* ≥ 10 extrem starke – verändern Korrektheit, Sicherheit, Zuverlässigkeit, Datenmodell oder Nutzererlebnis substanziell; lösen ein echtes Problem oder beseitigen ein echtes Risiko.
* ≥ 5 mittlere – spürbar nützlich, kein Kurswechsel.
* ≥ 15 leichte – kleine, reale Gewinne (bessere Fehlermeldung, fehlender Index, Log-Lücke, UX-Reibungspunkt).
Anti-Füller-Klausel: Jede braucht einen benennbaren Nutzen. Keine Kosmetik, keine spekulative Flexibilität, kein Aufblähen für Quoten – lieber ehrlich weniger mit Begründung. Findest du mehr: alle nennen und umsetzen.
Ablauf: erst vollständige Liste in `VERBESSERUNGEN.md` (Kategorie, Änderung, Nutzen, Aufwand/Risiko, Konfidenz), dann eigenständig komplett abarbeiten – Sicherheit/Datenintegrität zuerst, dann nach Wirkung. Endzustände nur gemäß Vollständigkeits-Pflicht; „gelistet, aber nicht umgesetzt" ohne Grund gibt es nicht.

## Etappe C – Design-Prüfung (PC / Smartphone / Tablet)
Responsivität in drei Klassen, Hoch- und Querformat; Tablet nutzt den Platz (Liste/Detail nebeneinander wo sinnvoll), ohne zweite Codebasis. Touch-Zielgrößen; Zustände je Hauptansicht (Laden/Leer/Fehler/Offline); Konsistenz (Begriffe, Formate, durchgängig Deutsch); Grund-Zugänglichkeit (Kontraste, Fokus, Labels, Tastatur); Formulare unter Realbedingungen (lange Namen, viele Einträge, Validierungsfehler nahe am Feld). Mängel direkt beheben; große Umbauten = Halte-Ausnahme 2. Dokumentieren, was nur am echten Gerät prüfbar ist → Geräte-Checkliste für mich.

## Etappe D – Android abschließen (inkl. Tablet)
Baubar machen, Konfiguration vollständig (Name, Paket-ID, Icons, Splash, nur nötige Berechtigungen); Debug-Build muss durchlaufen, Release so weit wie ohne finalen Schlüssel möglich; Signatur-Konzept dokumentieren (Warnhinweis: Schlüsselverlust unumkehrbar; Erzeugung nur nach kurzer Rückfrage zu Name/Passwort-Verwahrung); Tablet-Layout gemäß Etappe C; Offline/Push fertigstellen, Server-Gegenstücke → blockiert-extern.

## Etappe E – iOS vorbereiten (bis zur Mac-Grenze, inkl. iPad)
Plattformdateien anlegen/konfigurieren (Bundle-ID, Name, Icons, deutsche Berechtigungstexte, Orientierungen, iPad-Layout). Alles so weit, dass am Mac nur noch: öffnen, Signing, Build, Test, Upload. Nichts davon simulieren – stattdessen `docs/pruefbericht/IOS-UEBERGABE.md` Schritt für Schritt für einen Mac-Neuling (Reihenfolge, Konten/Zertifikate, bekannte Stolperfallen). Aktuelle Store-Anforderungen recherchieren statt annehmen; Änderbares als „bitte verifizieren" kennzeichnen.

## Etappe F – Deployment-Reife (nur Server & Domain fehlen)
Dokumentierte Beispiel-Env ohne echte Werte; Domain als Platzhalter an EINER Stelle; Reverse-Proxy/Container bereit für TLS + echte Domain; Migrationskette sauber, Startskript idempotent, Backup/Restore dokumentiert und lokal durchgespielt; `GO-LIVE.md` von DNS bis „erster Login", inkl. Rollback; lokale Generalprobe des kompletten Stacks.

## Etappe G – Bericht & Abschluss (nach Zyklus 3, hinter dem Abschluss-Gate)
`docs/pruefbericht/`: PRUEFABDECKUNG (3 Zyklen vollständig abgehakt), FEHLERLISTE und VERBESSERUNGEN (nur erlaubte Endzustände), ZWEITPRUEFUNG (Verlauf aller 3 Zyklen), `RELEASE-STATUS.md` mit drei Listen und Konfidenz-Markern: FERTIG (mit Beleg) · RESTLISTE (Server/Domain) · MAC-LISTE (→ IOS-UEBERGABE.md). Geräte-Checkliste. Finaler Testlauf + CI; wenn grün: Merge nach main + Push. Abschlussnotiz im Chat: 5 wichtigste Erkenntnisse, offene Entscheidungen (als konkrete Fragen), ob gemerged wurde, Kurzfassung der drei Listen.

## Epistemische Standards
Konfidenz-Marker bei jeder nicht-trivialen Aussage („Bestätigt:" / „Glaube ich:" / „Unsicher:" / „Weiß ich nicht."). Alles selbst nachrechnen und ausführen; frühere Ergebnisse – auch eigene und die von Subagenten – sind überprüfungsbedürftig. Keine erfundenen Bibliotheken, Versionen, Store-Richtlinien oder Konfig-Schlüssel; bei Unsicherheit „unsicher, bitte verifizieren". Ein „geprüft" ohne Abdeckungs-Haken und ein „fertig" ohne Beleg zählen nicht.

## Verboten
* Befunde als „offen"/„später"/„minor, ignoriert" hinterlassen, obwohl ohne externe Mittel lösbar – Vollständigkeits-Pflicht gilt für ALLES
* Den Auftrag „vergessen": Bei Unklarheit CLAUDE.md → STATUS.md → AUFTRAG.md lesen, nicht fragen, nicht raten, nicht stoppen
* Etappen/Pakete/Prüffragen auslassen – auch nicht fürs Token-Sparen
* Subagenten-Befunde zu Sicherheit ungeprüft übernehmen
* Tests löschen/skippen/aufweichen für grüne Läufe
* „Fertig" ohne Beleg; Restliste schönen; Quoten mit Füllern erreichen
* iOS-/Geräte-Schritte simulieren, die real Mac oder Gerät brauchen
* Merge eines roten Stands; Force-Push; History-Rewrite
* Irgendetwas nach außen außer GitHub-Push (Arbeits-Branch + main)
* Auf Freigaben warten, wo keine Halte-Ausnahme greift
* Beschönigen. Wenn etwas Murks ist, steht es so im Bericht.

--- ENDE ---
