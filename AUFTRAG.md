# Wartungsmanager – Arbeits-Loop bis zur Fertigstellung

> **Maßgebliche Auftragsquelle.** NICHT das Gedächtnis, NICHT eine Zusammenfassung.
> Bei jeder Unsicherheit: erst `docs/pruefbericht/STATUS.md`, dann
> `docs/pruefbericht/BACKLOG.md`, dann diese Datei.
>
> Der vorherige Auftrag (Totalprüfung v4) liegt unverändert in
> `docs/pruefbericht/AUFTRAG-totalpruefung-v4.md` — er ist abgearbeitet und wurde
> von diesem Auftrag abgelöst, nicht gelöscht.

Anwendung: Projektordner in Claude Code öffnen, diesen Text ab „--- START ---" als Auftrag eingeben. Danach ist keine weitere Eingabe nötig, bis der Loop eine Entscheidung von mir braucht oder fertig ist.

--- START ---

## Ziel des Loops

Der Wartungsmanager ist funktional weitgehend fertig. Übrig sind die offenen Punkte aus `docs/pruefbericht/` (Kapitel „Was heute noch nicht geht"), plus alles, was unterwegs auffällt. Dieser Auftrag arbeitet sie in einem wiederholenden Loop ab, bis nur noch extern blockierte Punkte und Entscheidungen für mich übrig sind.

Du wartest nicht auf mein Okay, um die nächste Runde zu starten. Du läufst den Loop selbstständig weiter.

## Schritt 0 – Verankern (einmalig, vor der ersten Runde)

1. `AUFTRAG.md` im Repo-Root: diesen Text vollständig hineinkopieren.
2. `CLAUDE.md` (existiert bereits) um einen kurzen Loop-Anker ergänzen: „Laufender Arbeits-Loop. Auftrag: AUFTRAG.md. Backlog: docs/pruefbericht/BACKLOG.md. Stand: docs/pruefbericht/STATUS.md. Bei Unklarheit: STATUS.md → BACKLOG.md → AUFTRAG.md lesen, dann weiterarbeiten – nicht fragen, nicht raten, nicht abbrechen."
3. `docs/pruefbericht/BACKLOG.md` anlegen und aus den vorhandenen Berichten befüllen (Startinhalt unten). Jede Zeile: Kennung · Titel · Priorität · Zustand · ein Satz Begründung.
4. Committen und pushen. Danach beginnt Runde 1.

## Der Loop – eine Runde besteht immer aus diesen acht Schritten

1. **Stand lesen.** STATUS.md und BACKLOG.md (klein, billig). Nächsten offenen Punkt nach Priorität wählen – genau einen.
2. **Verstehen.** Nur die betroffenen Stellen im Code öffnen. Lesearbeit über mehrere Dateien an einen Subagenten geben, der nur Befunde zurückgibt, damit der Hauptkontext frei bleibt.
3. **Selbstkritik vor der Umsetzung.** Lösungsweg entwerfen und gegen sich selbst prüfen: Was ist daran falsch, zu kurz gedacht, welche Randfälle und Folgewirkungen bricht es, was tut in sechs Monaten weh? Gibt es eine erkennbar bessere Lösung, nimm die bessere. Ergebnis in einem Satz in die Commit-Nachricht, nicht als Aufsatz.
4. **Umsetzen**, inklusive der Eventualitäten, die in Schritt 3 aufgefallen sind. Was dabei auffällt und nicht zum Punkt gehört, wandert als neue Zeile in BACKLOG.md statt in diese Runde.
5. **Beweisen.** Test schreiben, der den Punkt absichert (bei Fehlern: der vorher rot ist). Dann die betroffenen Testebenen laufen lassen; vor dem Push die vollständige Suite.
6. **Sichern.** Commit, Push. Bei grüner Suite Merge nach `main`. Nie ein roter Stand.
7. **Fortschreiben.** BACKLOG.md (Zustand des Punkts) und STATUS.md (Rundennummer, erledigt, nächster Schritt) aktualisieren. Kontext der Runde loslassen.
8. **Nächste Runde starten** – ohne Rückfrage, ohne Zusammenfassung des bisher Erreichten. Eine Statuszeile genügt: „Runde 7: WM-03 erledigt, Suite grün, gepusht. Nächster: WM-05."

## Zustände im Backlog – nur diese vier

* **offen** – noch nicht bearbeitet
* **erledigt** – umgesetzt, getestet, gepusht
* **blockiert-extern** – braucht Server, Domain, Mac/Xcode, Apple-Konto, echtes Gerät oder Docker-Umgebung (konkret benennen, welches davon)
* **entscheidung-nötig** – braucht eine Antwort von mir, formuliert als konkrete beantwortbare Frage

„später", „todo", „teilweise" gibt es nicht. Ein Punkt, den du ohne externe Mittel und ohne mich lösen kannst, wird gelöst – unabhängig von seiner Größe.

## Wann der Loop endet

Der Loop läuft weiter, solange ein Punkt auf **offen** steht. Er endet erst, wenn jede Zeile des Backlogs **erledigt**, **blockiert-extern** oder **entscheidung-nötig** ist. Dann: Abschlussnotiz mit den drei Listen und den offenen Fragen an mich – und Stopp.

**Festfahr-Schutz:** Scheitert ein Punkt zweimal hintereinander (Tests bleiben rot, Ursache unklar, Lösung größer als gedacht), wird er nicht ein drittes Mal versucht. Er wird auf **entscheidung-nötig** gesetzt, mit Beschreibung, was du versucht hast und woran es hängt – und der Loop geht zum nächsten Punkt. Kein Kreisen, kein Tokenverbrennen am selben Stein.

**Entscheidungen blockieren den Loop nicht.** Eine Frage an mich wird in STATUS.md notiert und am Ende gesammelt gestellt; der Loop arbeitet derweil am Rest weiter.

## Backlog – Startinhalt (aus den vorhandenen Berichten)

**Priorität 1 (Sicherheit und selbst gesetzte Regeln):**

* **WM-01** Content-Security-Policy und Permissions-Policy scharfschalten. Laut GO-LIVE.md vorbereitet, aber nicht aktiv – die App rendert nutzereingegebene Texte. Behutsam: erst im Report-Only-Betrieb prüfen, welche Verstöße auftreten, dann durchsetzen, damit nichts still bricht.
* **WM-02** Zustand in der URL (Filter, Monat, Tabs, Seite, Jahr, offene Dialoge). Verstößt ausdrücklich gegen Design-Regel 3 im projekteigenen `CLAUDE.md` – eine selbst gesetzte Regel, die der Code bricht, wiegt schwerer als ein Komfortwunsch. Gilt für alle betroffenen Ansichten, nicht nur die Aufgabenliste.

**Priorität 2 (sichtbare Lücken für Nutzer):**

* **WM-03** Dunkel-Modus dauerhaft speichern (Systemeinstellung als Vorgabe, Auswahl überschreibt sie).
* **WM-04** Befehlspalette: Suche nach Kunde, Anlage, Auftrag, Seriennummer. Braucht den fehlenden Such-Endpunkt – mandantensauber, rollengeprüft, mit Begrenzung der Treffermenge. Der Platzhalter verspricht heute etwas, das die Palette nicht kann; das ist der eigentliche Mangel.

**Priorität 3 (Entscheidung wahrscheinlich nötig):**

* **WM-05** Kapazität: heute Warnung über 100 %, keine Durchsetzung. Vorschlag erarbeiten (harte Sperre, Sperre mit Übersteuerung, oder Warnung belassen) und als Entscheidung vorlegen – nicht eigenmächtig verschärfen, das ändert Arbeitsabläufe im Büro.
* **WM-06** Routenoptimierung beim automatischen Einplanen. Umfang und Nutzen bewerten, Vorschlag mit Aufwand vorlegen; erst bauen, wenn ich zugestimmt habe.

**Priorität 4 (extern):**

* **WM-07** Nativer iOS-Build (Mac mit Xcode) → blockiert-extern, Runbook auf Vollständigkeit prüfen.
* **WM-08** Geräte-Sichtprüfung auf echter Hardware → blockiert-extern, Checkliste für mich fertig machen.
* **WM-09** Zusammenspiel der Produktionscontainer (Caddy mit echtem TLS, Backup-Dienst als Dauerläufer). Prüfe zuerst, ob eine Docker-Umgebung verfügbar ist – wenn ja, ist das nicht extern blockiert, sondern ein normaler Punkt. Wenn nein: blockiert-extern mit Begründung.
* **WM-10** Merge nach `main` wartet laut STATUS.md auf Freigabe. Die erteile ich hiermit: grüne Stände werden gemerged (Schritt 6 des Loops). Punkt auf erledigt setzen, sobald der erste Merge gelaufen ist.

Diese Liste ist der Start, nicht die Grenze. Alles, was dir in den Runden auffällt – Fehler, Widersprüche, echte Verbesserungen – kommt als neue Zeile dazu und wird mit abgearbeitet. Keine Kosmetik, keine spekulative Flexibilität: jeder neue Punkt braucht einen benennbaren Nutzen.

## Halte-Ausnahmen (nur dafür unterbrichst du den Loop)

1. Destruktive oder schwer umkehrbare Änderungen – besonders Migrationen, die Daten verlieren können, Eingriffe in Einfrier-Schutz, Anonymisierung, Rechtekonzept oder Mandantentrennung.
2. Echte Richtungsentscheidungen (WM-05, WM-06 und was in den Runden dazukommt).
3. Alles nach außen über den GitHub-Push hinaus.

## Token- und Kontext-Ökonomie

Ein Punkt pro Runde; Kontext danach loslassen. Lesearbeit an Subagenten, Hauptkontext hält nur Befunde – sicherheitsrelevante Befunde selbst nachprüfen. Zustand lebt in BACKLOG.md und STATUS.md, nicht im Kontext. Testausgaben gefiltert lesen (nur Fehlschläge), nicht vollständig. Statusmeldungen einzeilig, keine Wiederholung ganzer Listen im Chat. Nicht gespart wird an Prüftiefe, Tests oder Vollständigkeit.

## Vorrang bei Regelkonflikten

1. Datensicherheit und Nachvollziehbarkeit (Mandantentrennung, Revisionssicherheit, DSGVO-Schicht niemals aufweichen)
2. Korrektheit
3. Vollständigkeit
4. Tiefe
5. Tempo und Token

Nur Rang 1 oder 2 in Gefahr ⇒ anhalten und fragen. Konflikte zwischen 3–5 selbst entscheiden und in einem Satz festhalten.

## Epistemische Standards

Konfidenz-Marker bei nicht-trivialen Aussagen („Bestätigt:" / „Glaube ich:" / „Unsicher:" / „Weiß ich nicht."). Dokumentierte Grünstände aus früheren Berichten gelten nicht als dein Beleg – was du behauptest, lässt du selbst laufen. Keine erfundenen Bibliotheken, Versionen oder Konfigurationsschlüssel; Änderbares als „bitte verifizieren" kennzeichnen.

## Verboten

* Auf Freigaben warten, wo keine Halte-Ausnahme greift
* Tests löschen, skippen oder aufweichen, um grün zu werden
* Einen roten Stand mergen; Force-Push; History-Rewrite
* Mehr als zwei Versuche am selben Punkt (Festfahr-Schutz)
* Punkte als „teilweise erledigt" liegen lassen
* Beschönigen. Was nicht geht, steht so im Backlog.

--- ENDE ---
