# Design-Spezifikation Wartungsmanager · v1.1

Tokens stehen in der tokens.css im Frontend-Styles-Ordner. Immer dort nachsehen, nie Werte aus diesem Dokument ableiten.

## Inhaltsverzeichnis

| Kap. | Lesen wenn … |
|---|---|
| 1 | Designrichtung |
| 2 | Streitfall-Prinzipien |
| 3 | Navigation, Sidebar |
| 4 | Dashboard |
| 5 | Listen/Tabellen |
| 6 | Objektseiten |
| 7 | Zeitachse (Signature) |
| 8 | Formulare |
| 9 | Komponentenkatalog |
| 10 | Interaktionsmuster |
| 11 | Mobile Techniker-Ansicht |
| 12 | Umsetzungsreihenfolge |
| 13 | Freigabe-Checkliste |
| 14 | Änderungsprotokoll v1.0 → v1.1 |

## 1. Designrichtung „Werkstattpräzision"

Visuelle Welt der Nutzer: Typenschild, Prüfprotokoll, Messgerätedisplay. Vier Festlegungen:

1. **Technische Nüchternheit.** Keine Illustrationen, Maskottchen, Farbverläufe. Flache Flächen, 6 px Rundung. Tiefe durch Rand und Flächenwechsel, nicht Schatten.
2. **Petrol als Primärfarbe.** Standard-SaaS-Blau würde mit Info-Blau kollidieren. So bleibt Blau = „Hinweis".
3. **Monospace für Zahlen, die zählen.** Macht Spaltenvergleiche lesbar und referenziert Gerätedisplays.
4. **Signature-Element: Anlagen-Zeitachse** (Kap. 7). Das eine Element, an dem man das Produkt erkennt. Hier liegt die Boldness — überall sonst ruhig.

## 2. Zehn Prinzipien

1. Geschwindigkeit ist ein Designmerkmal. Reaktion unter 100 ms, notfalls optimistisch.
2. Das Objekt ist die Wahrheit.
3. Eine Datenquelle, mehrere Ansichten.
4. Maximal zwei Navigationsebenen.
5. Fünf Kennzahlen, nicht fünfzig.
6. Dokumente wohnen beim Objekt.
7. Farbe ist niemals die einzige Information.
8. Zurücknehmen statt nachfragen.
9. Gleiche Bedienung überall.
10. Mobil ist ein anderer Auftrag, nicht ein kleinerer.

## 3. Navigation

Feste linke Sidebar, einklappbar. Keine Untermenüs, scrollt nie.

7 Bereiche + Einstellungen = 8 Einträge. Benutzermenü zählt nicht mit. Ein neunter Bereich erfordert, dass ein anderer entfällt.

```
┌──────────────────┐
│ Wartungsmanager  │  Logo + Mandantenwechsel
├──────────────────┤
│ ⌘K  Suchen…      │  Befehlspalette, immer sichtbar
├──────────────────┤
│ ▣  Übersicht     │
│ ⚙  Anlagen       │  ← Kernobjekt
│ ✓  Aufträge      │
│ ⟳  Wartungsplan  │
│ ⌂  Kunden        │
│ ▤  Ersatzteile   │
│ ↗  Berichte      │
├──────────────────┤
│ ⊙  Einstellungen │  unten fixiert
│ ⊕  Benutzer      │  Kontomenü, kein Bereichseintrag
└──────────────────┘
```

- Aktiver Eintrag: 2 px Balken links in `--primary`, Fläche `--bg-subtle`. Kein Schriftgewicht-Wechsel.
- Zähler-Badges nur bei Handlungsbedarf.
- Zweite Ebene: horizontale Tabs am Seitenkopf, keine zweite Sidebar.
- Breadcrumb maximal dreistufig, jede Stufe klickbar.
- Kein App-interner Zurück-Button. Browser-Zurück muss funktionieren.
- Jeder Zustand hat eine URL.

## 4. Dashboard

Drei Fragen: Was ist überfällig? Was wird diese Woche fällig? Was ist offen?

```
┌────────────────────────────────────────────────────────────┐
│ Guten Morgen, <Name>                          Mo, 27. Juli  │
│                                                              │
│ ┌──────────┐ ┌──────────┐ ┌──────────┐ ┌──────────┐         │
│ │    3     │ │    11    │ │    7     │ │    2     │         │
│ │überfällig│ │  7 Tage  │ │  offen   │ │ Störung  │         │
│ └──────────┘ └──────────┘ └──────────┘ └──────────┘         │
│                                                              │
│ Überfällig                                          alle →   │
│ ⬤ AN-2041  Heizzentrale Nord    Prüfung   14 T. über         │
│ ⬤ AN-1188  Kälteanlage Halle 2  Wartung    6 T. über         │
│                                                              │
│ Diese Woche fällig                                  alle →   │
│ …                                                            │
└────────────────────────────────────────────────────────────┘
```

- Kacheln sind **Filtereinstiege**, keine Dekoration. Klick führt in die gefilterte Liste.
- **Keine Diagramme.** Sie gehören in „Berichte".
- Keine Begrüßungsanimation, kein Wetter, keine „Tipp des Tages"-Karte.
- Leerer Zustand = gutes Zeichen: „Nichts überfällig. Nächste Fälligkeit: 4. August, Kälteanlage Halle 2."

## 5. Liste (Tabelle)

Der am häufigsten benutzte Seitentyp.

```
┌──────────────────────────────────────────────────────────────┐
│ Anlagen                                       + Neue Anlage   │
│ ┌──────────────┐                                              │
│ │ Suchen…      │  Status ▾  Kunde ▾  Typ ▾  Standort ▾   ⋯    │
│ └──────────────┘                                              │
│ 2 Filter aktiv · 47 von 1.284                  zurücksetzen   │
├────┬──────────┬───────────────────┬──────────┬──────────────┤
│ ☐  │ ID       │ Bezeichnung       │ Status   │ Nächste Prüf.│
├────┼──────────┼───────────────────┼──────────┼──────────────┤
│ ☐  │ AN-2041  │ Heizzentrale Nord │ ⬤ Überf. │ 13.07.2026   │
│ ☐  │ AN-1188  │ Kälteanl. Halle 2 │ ⬤ Fällig │ 04.08.2026   │
└────┴──────────┴───────────────────┴──────────┴──────────────┘
│ 3 ausgewählt · Termin planen · Zuweisen · Löschen            │
└──────────────────────────────────────────────────────────────┘
```

- Zeilenhöhe `--row-h` (44 px), Kompakt `--row-h-compact` (36 px). Wahl pro Nutzer gespeichert.
- IDs, Datum, Zahlen in Monospace. Zahlen rechtsbündig.
- Klick auf Zeile = öffnen. Checkbox/⋯ = nicht öffnen. Trefferbereich darf Checkbox nicht überdecken.
- Spalten konfigurierbar, pro Nutzer und Liste gespeichert.
- Kopfzeile klebt vertikal, erste Spalte klebt horizontal.
- Keine Zebrastreifen. Hover `--bg-subtle`, Selektion `--primary-subtle` mit 2 px Balken links.
- Kein Endlos-Scroll. Serverseitig 50 pro Seite mit Sprungfeld.
- Vier Zustände Pflicht (Laden/Leer/Leer-nach-Filter/Fehler).
- Fehler in der Tabelle, nicht als Toast.
- Mehrfachauswahl: Aktionsleiste am **unteren** Rand (dort ist der Blick).

## 6. Objektseite

Identischer Aufbau für Anlage, Kunde, Auftrag, Vertrag, Ersatzteil. Einmal als Vorlage bauen.

```
┌───────────────────────────────────────────────┬───────────────┐
│ ← Anlagen                                      │               │
│                                                │ Kunde         │
│ Heizzentrale Nord                              │ Meier GmbH →  │
│ AN-2041 · Viessmann Vitocrossal · Bj. 2019     │               │
│ ⬤ Prüfung überfällig (14 Tage)                 │ Standort      │
│                                                │ Werk Nord     │
│ [Wartung anlegen] [Störung melden] ⋯           │ Halle 1, UG   │
├────────────────────────────────────────────────┤               │
│ Übersicht │ Zeitachse │ Wartungen │ Dokumente  │ Verantwortl.  │
├────────────────────────────────────────────────┤ M. Schulz     │
│                                                │               │
│ Stammdaten          Fristen                    │ Betriebsstd.  │
│ Hersteller  …       Nächste Prüfung  13.07.    │ 14.208 h      │
│ Modell      …       Intervall        12 Mon.   │               │
│ Serien-Nr.  …       Letzte Prüfung   13.07.    │ Vertrag       │
│                                                │ WV-0071   →   │
└───────────────────────────────────────────────┴───────────────┘
```

- **Kopf:** Titel, Monospace-Identitätszeile, Status (Farbe+Text), max. 2 Primäraktionen, Rest im ⋯.
- **Rechte Spalte (`--aside-w`, 320 px):** nur Beziehungen zu anderen Objekten, als Links mit Typ-Label. Scrollt mit, klebt nicht.
- Tabwechsel nie zu weißer Fläche. Immer Skelett.
- Inline-Bearbeitung: Klick = editierbar, Enter = speichern, Escape = verwerfen. Kein globaler Bearbeiten-Modus.

## 7. Zeitachse — Signature-Element

Das Unterscheidungsmerkmal des Wartungsmanagers. Jede Anlage hat diese vertikale Achse.

```
14.08.2026  ┃
            ┣━ ▪ Prüfung fällig                geplant
            ┃    Sicherheitsprüfung · M. Schulz
13.07.2026  ┃
            ┣━ ◆ Störung behoben               4 h 20 m
            ┃    Umwälzpumpe getauscht · 2 Teile
            ┃    ↳ AU-3391 · 3 Fotos · Protokoll.pdf
02.05.2026  ┃
            ┣━ ⬤ Wartung durchgeführt
            ┃    Jahreswartung · Checkliste 18/18
11.03.2019  ┃
            ┗━ ○ Inbetriebnahme
```

- Datumsspalte Monospace, 96 px, rechtsbündig. Achse 1 px in `--border-strong`.
- Marker nach Typ durch **Form UND Farbe**: Wartung = gefüllter Kreis ⬤, Prüfung = Quadrat ▪, Störung = Raute ◆, Reparatur = Kreis mit Punkt ⊙, Erfassung = leerer Kreis ○.
- Geplante Einträge oberhalb der Gegenwart, gedämpft, Rahmen statt Füllung.
- Jeder Eintrag aufklappbar: Fotos, Dokumente, verbrauchte Teile, Zeiten, Unterschrift.
- **Einträge sind unveränderlich.** Korrekturen = neuer Eintrag mit Verweis auf den korrigierten. Kein Überschreiben. Das ist die Grundlage der Nachweisfähigkeit.
- **PDF-Export ist Pflicht**, filterbar nach Zeitraum und Ereignistyp, serverseitig erzeugt. Das ist die Funktion, für die Betriebe zahlen.

## 8. Formular

```
┌────────────────────────────────────────────┐
│ Wartung anlegen                            │
├────────────────────────────────────────────┤
│                                            │
│ Anlage *                                   │
│ ┌──────────────────────────────────┐       │
│ │ AN-2041 · Heizzentrale Nord      │       │
│ └──────────────────────────────────┘       │
│                                            │
│ Typ *                                      │
│ ┌──────────────────────────────────┐       │
│ │ Jahreswartung                  ▾ │       │
│ └──────────────────────────────────┘       │
│                                            │
│ Fällig am *                                │
│ ┌──────────────────────────────────┐       │
│ │ 13.07.2026                       │       │
│ └──────────────────────────────────┘       │
│                                            │
│ Techniker                                  │
│ ┌──────────────────────────────────┐       │
│ │ M. Schulz                        │       │
│ └──────────────────────────────────┘       │
│                                            │
│ Bemerkung                                  │
│ ┌──────────────────────────────────┐       │
│ │                                  │       │
│ │                                  │       │
│ └──────────────────────────────────┘       │
│                                            │
│              [Abbrechen]  [Wartung anlegen]│
│                                            │
│ Entwurf gespeichert um 14:32               │
└────────────────────────────────────────────┘
```

- **Einspaltig. Immer.** Maximale Feldbreite `--form-max` (560 px).
- Label über dem Feld, immer sichtbar. Kein Platzhalter als Label. * = Pflichtfeld.
- Max. 5 Pflichtfelder. Mehr = Prozess falsch modelliert.
- Validierung beim Verlassen des Feldes, mit Lösung: „Prüfintervall in Monaten, z. B. 12."
- Automatisches Zwischenspeichern als Entwurf ab 30 Sekunden.
- Langformulare: Fortschrittsbalken und Abschnittsköpfe, keine Wizard-Schritte mit Zurück-Verlust.

## 9. Komponentenkatalog

### 9.1 Button
| Variante | Verwendung | Aussehen |
|---|---|---|
| Primär | genau eine pro Bildschirmbereich | Fläche `--primary`, Text `--on-primary` |
| Sekundär | Nebenaktionen | Rand `--border-strong`, Fläche `--bg-surface` |
| Unauffällig | Aktionen in Tabellen/Köpfen | nur Text, Hover `--bg-subtle` |
| Destruktiv | Löschen, Widerrufen | Text/Rand `--status-over`; gefüllt nur im Bestätigungsdialog |

Größen: 32/36 (Standard)/44 (mobil)/`--touch-glove` (56, Handschuh).
Beschriftung: Verb + Objekt, Satzschreibweise. „Wartung anlegen" → Meldung „Wartung angelegt" → Historie „Wartung angelegt". Dasselbe Wort durchgehend.

### 9.2 Status-Badge
Immer Punkt + Text. `--text-2xs`, Versalien, +0,04em, `--radius-sm`, Innenabstand 2/8 px.
Zwei Vokabulare (Anlage vs. Auftrag), feste Zuordnung Status→Farbe in der ganzen App.

### 9.3 Eingabefeld
36 px Desktop / 44 px Touch. Rand `--border-strong`, `--radius-md`.
Fokus: Rand `--primary` + 2 px Ring. Fehler: Rand `--status-over`, Meldung darunter, `aria-invalid`.
Zahlenfelder: `inputmode="decimal"`, Monospace, rechtsbündig, Einheit innerhalb des Feldes.

### 9.4 Auswahl
Unter 8: Auswahlliste. Über 8: Tippsuche. Über 500: serverseitig. Mehrfach: Chips mit Einzelentfernung, ab 4: „+3 weitere".

### 9.5 Dialog · Panel · Sheet
Dialog 480 px für ≤ 4 Felder. Panel von rechts 480–640 px. Sheet von unten mobil.
Fokus gefangen, Escape schließt, Klick außerhalb nur bei sauberem Formular. Verschachtelte Dialoge verboten.

### 9.6 Toast
Unten rechts / oben mobil. Max 3 gleichzeitig. 4 s Erfolg, 8 s Rückgängig, dauerhaft Fehler.
Kein Toast für Sichtbares — verschwindet die Zeile, braucht es „Rückgängig", nicht „Erfolgreich gelöscht".

### 9.7 Befehlspalette (⌘K / Strg+K)
Sucht: Anlagen (ID, Bezeichnung, Seriennummer), Kunden, Aufträge, Dokumente, Standorte.
Bietet: Aktionen + Navigation. Gruppiert mit Typ-Label. Ohne Eingabe: letzte 5 Objekte.
Antwortzeit unter 150 ms. Bei Bedarf lokaler Zwischenspeicher.

### 9.8 Leerer Zustand
Was fehlt + warum normal + Primärbutton + optional Erklärlink. Keine Illustration, kein Icon über 32 px.

### 9.9 Weitere Bausteine
Tabs · Chip-Filterleiste · Seitennavigation · Checkliste (Kap. 11) · Zeitachse (Kap. 7) · Dateiliste mit Vorschau · Kennzahlkachel · Bereichsüberschrift · Trennlinie · Tooltip (nur Erklärung, niemals einzige Infoquelle) · Avatar · Ladeskelett.

## 10. Interaktionsmuster

### 10.1 Zurücknehmen statt nachfragen
Alles Wiederherstellbare sofort ausführen, Toast mit „Rückgängig" 8 s. Bestätigungsdialog nur bei: endgültigem Löschen, Protokollabschluss, Massenaktion > 20, Rechteänderung.
Löschdialog benennt was verloren geht. Button = Verb „Löschen", nicht „OK".

### 10.2 Optimistisch
Zustandswechsel, Zuweisungen, Haken, Kommentare sofort. Serverfehler: zurücksetzen + Toast. Ausnahme: Anlegen mit serverseitiger Nummer → echtes Warten mit Skelett.

### 10.3 Suchen und Filtern
Ganzer Bereich, nicht sichtbare Seite. Entprellung 200 ms. Filter als Chips mit lesbarem Wert. Statuszeile. Filterzustand in URL. Gespeicherte Ansichten in V1.

### 10.4 Tastaturbedienung
| Taste | Wirkung |
|---|---|
| ⌘K / Strg+K | Befehlspalette |
| / | Fokus Suchfeld |
| g dann a | Anlagen (d=Übersicht, u=Aufträge, k=Kunden, w=Wartungsplan) |
| n | Neu im aktuellen Bereich |
| ↑ ↓ | Zeilenmarkierung |
| Enter | Öffnen |
| e | Bearbeiten |
| Escape | Schließen/Abbrechen |
| ⌘Enter | Formular speichern |
| ? | Kürzelübersicht |

### 10.5 Fehler und Berechtigungen
Fehler wo die Ursache liegt. Nie vage. Fehlende Berechtigung erklärt statt versteckt: Button sichtbar + deaktiviert + Tooltip. Fehlercode klein und kopierbar.

### 10.6 Dark Mode
System/Hell/Dunkel, Standard System. Nur Werte aus tokens.css. Kein filter:invert. Weniger Schatten, mehr Flächenunterschied. Bilder und PDFs nicht abdunkeln.

## 11. Mobile Techniker-Ansicht

### 11.1 Fünf Aufgaben, sonst nichts
1. Was steht heute an
2. Anlage finden (QR-Code am Typenschild)
3. Checkliste/Protokoll, Fotos, Zählerstand
4. Störung melden
5. Nachsehen was beim letzten Mal war

### 11.2 Aufbau

```
┌─────────────────────────────┐
│ Heute            27. Juli   │
│                             │
│ ┌───────────────────────┐   │
│ │ ⬤ ÜBERFÄLLIG          │   │
│ │ Heizzentrale Nord     │   │
│ │ AN-2041 · Werk Nord   │   │
│ │ Sicherheitsprüfung    │   │
│ │ [ Starten ]           │   │
│ └───────────────────────┘   │
│ ┌───────────────────────┐   │
│ │ ⬤ FÄLLIG HEUTE        │   │
│ │ …                     │   │
│ └───────────────────────┘   │
├─────────────────────────────┤
│ Heute  Anlagen  Suche  Ich  │
└─────────────────────────────┘
```

Untere Leiste mit vier Zielen. Kein Hamburger-Menü. Primäraktion unten im Daumenbereich.

### 11.3 Harte Regeln
- Trefferfläche `--touch-min` (44 px), Handschuh `--touch-glove` (56 px)
- Kein horizontales Scrollen. Kein Text unter `--text-xs` (12 px).
- Foto = erstklassige Funktion, kein Dateianhang. Kamera direkt aus Checkliste.
- QR-Code am Typenschild öffnet die Anlage direkt.
- Zählerstand: großes Monospace-Feld, Zifferntastatur, letzter Wert zum Vergleich, Plausibilitätswarnung bei Rückschritt.
- Offlinefähigkeit = Grundausstattung. Lokal halten, nachsenden, „3 Einträge warten", Konflikt mit Hinweis.

### 11.4 Checkliste
Ein Prüfschritt pro Zeile, volle Breite. Drei Zustände: offen/OK/Beanstandung. Beanstandung öffnet automatisch Notiz+Foto. Fortschritt „12 von 18". Abschluss erst wenn alle Pflichtschritte erledigt, Sprungliste zu fehlenden. Kundenunterschrift. PDF erzeugen. Korrektur nach Abschluss als neuer Eintrag.

### 11.5 Vorlagenbibliothek
Fertige Checklisten je Anlagentyp, vom Betrieb anpassbar.

## 12. Umsetzungsreihenfolge

**P0 — vor dem ersten Bildschirm:**
1. tokens.css + Tailwind-Mapping + Lint-Regel
2. Inter + JetBrains Mono self-hosted
3. Beide Farbmodi von Anfang an
4. Layoutrahmen: Sidebar, Kopfzeile, Inhalt, rechte Spalte, Breakpoints
5. Routing mit URL-Zuständen
6. Basiskomponenten

**P1 — Kern:**
7. Tabelle mit allen Features
8. Objektseite als Vorlage
9. Zeitachse + PDF-Export
10. Befehlspalette
11. Dashboard
12. Formularvorlage mit Entwurfsspeicherung
13. Massenimport Anlagen

**P2 — Techniker:**
14. Mobile Tagesansicht
15. Checkliste
16. Offline + Warteschlange + Konflikt
17. QR-Scan
18. Unterschrift + PDF-Protokoll

**P3 — Reife:**
19. Gespeicherte Ansichten
20. Kürzel + ?-Übersicht
21. Benachrichtigungen
22. Berichte mit Diagrammen
23. Kompaktmodus
24. Kalender/Kanban/Karte

**Nicht V1:** Canvas · Extra-Themes · individuelle Dashboards · benutzerdefinierte Felder · Automatisierungsbaukasten

## 13. Freigabe-Checkliste

Ein Kreuz = nicht freigeben:

- ☐ Mehr als zwei Primäraktionen
- ☐ Status nur durch Farbe
- ☐ Hex/px/ms-Wert außerhalb tokens.css
- ☐ Fokus nicht sichtbar
- ☐ Liste ohne alle vier Zustände
- ☐ Bestätigungsdialog für Rückgängigmachbares
- ☐ Mehrspaltige Formulare
- ☐ Platzhalter statt Label
- ☐ Fehlermeldung ohne Handlungsanweisung
- ☐ Mobil: Trefferziel < 44 px oder Schrift < 16 px
- ☐ Navigationsebene 3 oder 9. Sidebar-Eintrag
- ☐ Zustand ohne URL
- ☐ Animation > 300 ms oder reduced-motion nicht behandelt
- ☐ Nur in einem Farbmodus geprüft
- ☐ Diagramm im Dashboard
- ☐ Kürzel feuert bei fokussiertem Eingabefeld
- ☐ Verbotener Begriff (Asset, Objekt, Ticket, Vorgang, Service, Incident)
- ☐ Zeitachsen-Eintrag überschrieben statt korrigiert

## 14. Änderungen v1.0 → v1.1

| Was | Warum |
|---|---|
| `--text-muted` #667085 → #5C6675 (hell), #7C8391 → #949CAA (dunkel) | v1.0 nur gegen Weiß geprüft, fiel auf --bg-subtle und --bg-inset durch |
| `--border-strong` #8D95A3 → #798294 (hell), #667085 → #737D8E (dunkel) | Unter 3:1 auf allen Flächen außer Weiß |
| `--status-idle` = `--text-muted` | Gleicher Fehler wie text-muted, gleiches Fix |
| `--status-active` neu (= --primary) | „Fällig" und „In Arbeit" hatten dieselbe Farbe obwohl nur eines Warnung ist |
| Zwei getrennte Statusvokabulare (Anlage / Auftrag) | Waren vermischt |
| Sidebar: 7 Bereiche + Einstellungen, Benutzermenü zählt nicht | „8 Einträge" widersprach 9 abgebildeten Zeilen |
| `--on-primary` statt `--text-inverse` auf Buttons | Dark Mode: auf #5FD3DE gehört dunkler Text (10:1), nicht weißer (1.77:1) |
| `--touch-glove` (56 px), `--spinner-delay` (400 ms) | Als Anforderung beschrieben, Token fehlte |
| Tastatur-Wächter | Kürzel hätten beim Tippen in Feldern gefeuert |
| Deutsche Formate, Zeitzone, Icons, Druck, Mandantenanzeige, data-testid | Fehlten komplett |
| Zeitachsen-Einträge unveränderlich | War implizit, Grundlage der Nachweisfähigkeit |
| Formular-Wireframe | Fehlte, obwohl Formular ein eigener Seitentyp ist |
