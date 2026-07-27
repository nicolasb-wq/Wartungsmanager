# Geräte-Checkliste — was nur auf echter Hardware prüfbar ist

Diese Liste ist der **ehrliche Rest**: alles, was in dieser Umgebung nicht nachweisbar war, weil dazu
ein echtes Gerät in der Hand gehört. Was automatisiert läuft, steht darunter — damit klar ist, was
schon abgedeckt ist und wofür sich das Gerät wirklich lohnt.

## Vorher wissen

- **Testmodus ist an** (Org-Einstellung „Externe Mails im Testmodus"): E-Mails gehen an die
  Betriebsadresse, nicht an Kunden. Für einen echten Geräte-Durchgang **anlassen**.
- Ein zweites Admin-Konto anlegen, bevor irgendetwas ausprobiert wird. Ohne Admin gibt es keine
  Passwort-Wiederherstellung.

---

## A — Handy (Techniker im Feld)

| # | Handlung | Worauf achten | ok? |
|---|---|---|---|
| A1 | App über „Zum Startbildschirm hinzufügen" installieren, dann starten | Startet ohne Browserleiste, Anmeldung bleibt erhalten | ☐ |
| A2 | „Heute" öffnen, Techniker wählen, Wartung starten | Alle Knöpfe mit dem **Daumen** treffbar, ohne zu zielen | ☐ |
| A3 | Checkliste komplett durchgehen, dabei **Flugmodus** einschalten | Erfassung läuft weiter, Hinweis „offline" erscheint | ☐ |
| A4 | Mangelfoto **mit der echten Kamera** aufnehmen (nicht aus der Galerie) | Foto erscheint, App bleibt flüssig, Speicher reicht | ☐ |
| A5 | Unterschrift mit dem **Finger** leisten (nicht mit Maus) | Linie folgt dem Finger ohne Versatz, keine Aussetzer | ☐ |
| A6 | Protokoll abschließen, dann Flugmodus aus | Synchronisiert von selbst, Zähler geht auf 0 | ☐ |
| A7 | Gerät ins **Querformat** drehen, während ein Dialog offen ist | Dialog bleibt bedienbar, Knöpfe nicht abgeschnitten | ☐ |
| A8 | Mit **Handschuhen** bedienen (Arbeitshandschuh, kein Touch-Handschuh) | Tab-Leiste und Start-Knopf noch treffbar | ☐ |
| A9 | **Draußen bei Sonne** die Statusfarben lesen (fällig/überfällig) | Unterschied auch bei Blendung erkennbar | ☐ |
| A10 | Akku unter 20 %, Energiesparmodus an | App reagiert, Autosave läuft weiter | ☐ |
| A11 | Mit **Schriftgröße auf Maximum** (Systemeinstellung) durch „Heute" | Nichts überlappt, nichts abgeschnitten | ☐ |
| A12 | Mit **Screenreader** (TalkBack/VoiceOver) einen Prüfpunkt setzen | Jeder Knopf wird sinnvoll benannt | ☐ |

## B — Tablet (Büro/Dispo unterwegs)

| # | Handlung | Worauf achten | ok? |
|---|---|---|---|
| B1 | „Aufgaben" im **Hochformat** öffnen | Tabelle scrollt **in sich**, die Seite selbst nicht seitwärts | ☐ |
| B2 | Dieselbe Seite im **Querformat** | Kein Sprung, kein Abschneiden | ☐ |
| B3 | Einsatzplan (Woche) mit Termin verschieben per Finger | Ziehen/Tippen trifft, Bestätigung erscheint | ☐ |
| B4 | Angebot als PDF öffnen | PDF öffnet im Systemviewer, Datei hat einen sinnvollen Namen | ☐ |
| B5 | Mit **externer Tastatur** durch ein Formular tabben | Fokus sichtbar, Reihenfolge logisch, ⌘/Strg+Enter speichert | ☐ |

## C — Rechner (Büro)

| # | Handlung | Worauf achten | ok? |
|---|---|---|---|
| C1 | Rechnung erfassen, stellen, PDF prüfen | Beträge stimmen, Nummer fortlaufend | ☐ |
| C2 | Mahnung senden (Testmodus) | Mail kommt an der Betriebsadresse an, PDF hängt dran | ☐ |
| C3 | Kunden-CSV exportieren, in Excel öffnen | Umlaute korrekt, Spalten getrennt | ☐ |
| C4 | Dunkelmodus des Systems einschalten | Alle Seiten lesbar, Statusfarben unterscheidbar | ☐ |
| C5 | Browser-Zoom 200 % | Nichts abgeschnitten, Navigation erreichbar | ☐ |
| C6 | Zwei Fenster gleichzeitig: dieselbe Rechnung bearbeiten | Der zweite bekommt einen Konflikt-Hinweis, keine stille Überschreibung | ☐ |

## D — iOS (erst mit Mac möglich)

Siehe `IOS-UEBERGABE.md`. Ohne Mac ist keine iOS-App baubar, also auch nichts prüfbar.

---

## Was AUTOMATISIERT nachgewiesen ist (kein Gerät nötig)

Damit die Liste oben nicht doppelt Arbeit macht — das folgende läuft in
`frontend/e2e/geraete-zustaende-e2e.mjs`, `responsive-e2e.mjs` und `a11y-e2e.mjs` bei jedem
Testlauf im echten Chromium:

| Nachweis | Wie |
|---|---|
| Navigation schaltet richtig um (Sidebar ab 768 px, sonst Tab-Leiste) | 5 Formate, **beide Ausrichtungen** |
| Kein horizontaler Überlauf des Dokuments | gemessen (`scrollWidth − clientWidth`) auf der breitesten Tabellenseite |
| Touch-Ziele ≥ 44 × 44 px | **gemessene** Boundingbox von Tab-Leiste, Techniker-Auswahl, Start-Knopf |
| Ladefehler ≠ Leerzustand | API-Antwort im Browser abgebrochen, Anzeige geprüft (Heute, Aufgaben, Plan) |
| „Erneut versuchen" vorhanden | Text geprüft |
| axe-core ohne blockierende Verstöße | mehrere Seiten, hell **und** dunkel |
| Tastaturbedienung der Kernflows | eigener Screenreader-/Tastatur-Durchgang (Erstprüfung) |
| Safe-Area (Notch/Home-Indikator) | CSS-Variablen gesetzt und im Layout verwendet — **nur Code-Prüfung**, kein echtes Notch-Gerät |

## Was WEDER automatisiert NOCH geprüft ist — und warum

Ehrlich benannt, statt als „erledigt" geführt:

- **Echte Touch-Eingabe.** Playwright klickt; ein Finger ist breiter, ungenauer und verdeckt das
  Ziel. Die 44-px-Messung ist die Vorbedingung, nicht der Beweis.
- **Kamera, Unterschrift mit dem Finger, Sonnenlicht, Handschuhe, Akku.** Hardware und Umgebung —
  in einem Container nicht simulierbar.
- **Systemschriftgröße und Systemzoom auf Mobilgeräten.** Chromium im Container kennt die
  iOS-/Android-Textskalierung nicht.
- **Echte Netzqualität** (schwaches LTE, wechselnde Funkzellen). Die Tests kennen nur „online" und
  „offline", nicht „langsam und wackelig". Das ist die realistischste Feldsituation und die am
  schlechtesten abgedeckte.
- **Drucken.** Die Druckansicht ist per CSS vorbereitet und im Code geprüft, aber nie auf Papier
  gelegt worden.

---

# Totalprüfung v2 — Design/UX/A11y-Durchgang (Etappe C, 2026-07-27)

Geprüft gegen die projekteigenen Regeln (`.claude/rules/ui-design.md`, `docs/design/SPEC.md`).
Kein Browser-Lauf möglich (Quellen-Review); die Zustandsmatrix ist best-effort aus dem Code.

## Bereits behoben (datenkritisch, Etappe C)
- **FE-3/B1:** farbloser Teilausfall-Banner (`--color-due` undefiniert) → `--color-warn`. ✅
- **FE-1:** geteilter `['tasks']`-Schlüssel mit Overlay-Divergenz (Offline-Phantombuchungen). ✅
- **FE-2:** „heute" als UTC- statt Berlin-Tag (Überfällig/Mahnen/Vorbelegungen). ✅
- **B7:** Dashboard zeigte beim Laden/Fehler stilles „0/€0,00" → „…"/„—" + Retry-Banner. ✅

## Zustandsmatrix (L=Ladeskelett · E=Leer+Aktion · F=Filter-Leer+Reset · Err=Fehler-im-Bereich+Retry)
| Ansicht | L | E | F | Err |
|---|:--:|:--:|:--:|:--:|
| Übersicht/Dashboard | ✓ „…" beim Laden | ⚠ nur /health | – | ✓ Retry-Banner (B7 ✅) |
| Aufgaben | ⚠ Text statt Skelett (B2) | ✓ | ⚠ ohne Reset (B4) | ✓ |
| Heute | ✓ | ✓ | – | ✓ |
| Kunden | ✓ | ✓ | ✓ | ✓ | ← Referenz („best-in-class") |
| Rechnungen | ✓ | ✓ | – | ✓ |
| Offene Posten | ✓ | ✓ | – | ✓ |
| Verträge | ✓ | ✓ | – | ✓ |
| Einsatzplan | ⚠ Text (B2) | ✓ | – | ⚠ ohne Retry (B3) |
| Plan | ✓ | ✓ | – | ✓ | ← Referenz |
| Auswertungen | ⚠ Text (B2) | ✓ | – | ⚠ ohne Retry (B3) |
| Angebote | ✓ | ✓ | – | ✓ |
| Verkaufschancen | ✓ | ✓ | – | ✓ |
| Lager | ✓ | ✓ | – | ✓ |
| Nachrichten | ⚠ Text | ✓ | – | ✗ keiner (C8) |

## Restliste Design (echt, nicht datenkritisch — Politur/Regelkonformität)
- **B2** Ladeskelett (`ListSkeleton`) statt Text auf Aufgaben/Einsatzplan/Auswertungen/Nachrichten.
- **B3** „Erneut versuchen" (`LoadError`) auf Einsatzplan/Auswertungen ergänzen.
- **B4** „Filter zurücksetzen" auf Aufgaben (wie Kunden).
- **B5** Schmutziges Formular NICHT bei Klick außerhalb verwerfen + Escape/Fokusfalle
  (Kunden-/Vertrag-Dialog → `useModalA11y`).
- **B6** Mandant (`orgName`) dauerhaft in der App-Hülle sichtbar.
- **C1** Knopf-Ladezustand mit unveränderter Breite + Spinner erst nach 400 ms (`--spinner-delay`).
- **C2** Formulare einspaltig (SPEC §8) — mehrere `grid-cols-2` in Formularen.
- **C3** Monospace für Nummern/Datum in Tabellen konsistent.
- **C4** Aufgabenstatus im „Auftrag"-Farbvokabular (`StatusBadge`).
- **C5**–**C8**, **D** Nav-Aktivzustand, Touch-Ziele Tabellen-Aktionen, Label statt Placeholder,
  Nachrichten-Fehlerzustand, Token statt `text-white`, globale Tastaturschicht (⌘Enter/„/"/„g a").

Diese werden in Etappe B/C-Politur bzw. F abgearbeitet; keine blockiert den Go-Live datenkritisch.
