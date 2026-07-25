---
paths:
  - "frontend/src/**/*.tsx"
  - "frontend/src/**/*.ts"
  - "frontend/src/**/*.css"
description: UI-Vorgaben Wartungsmanager. Lädt nur bei Arbeit an Oberflächen-Dateien.
---

# UI-Regeln (pfadgebunden)

## Zustände sind Pflicht

Jede Liste und jede datenladende Ansicht braucht vier Zustände. Fehlt einer = nicht fertig:

1. **Laden** — Skelett in endgültiger Zeilenhöhe. Kein Spinner, kein Layoutsprung.
2. **Leer ohne Daten** — „Noch keine Anlagen erfasst." + Import + Anlegen.
3. **Leer nach Filterung** — „Keine Anlage passt zu diesen Filtern." + Filter zurücksetzen.
4. **Fehler** — im Bereich, nicht als Toast. „Anlagen konnten nicht geladen werden." + „Erneut versuchen".

Buttons: Normal, Hover, Aktiv, Fokus, Deaktiviert — plus Ladezustand mit unveränderter Breite.
Button-Spinner erst nach 400 ms zeigen — vorher nichts.

## Statusfarben: zwei getrennte Vokabulare

| Anlage | Token |
|---|---|
| Im Plan | `--status-ok` |
| Fällig | `--status-due` |
| Überfällig | `--status-over` |
| Archiviert | `--status-idle` |

| Auftrag | Token |
|---|---|
| Offen | `--status-info` |
| In Arbeit | `--status-active` |
| Erledigt | `--status-ok` |
| Störung | `--status-over` |
| Abgebrochen | `--status-idle` |

## Tastatur

Kürzel (`g a`, `n`, `e`, `/`) feuern **nur**, wenn kein Eingabefeld fokussiert ist und kein Dialog offen ist. `Escape` schließt. `⌘Enter` speichert Formulare.

## Weitere Regeln

- „Klick außerhalb schließt" nur bei sauberen Formularen. Schmutzige bleiben offen mit Hinweis.
- Icons: Lucide, 20 px, Strichstärke 1.5, `currentColor`, `aria-hidden` wenn Textlabel daneben. Nie Icon ohne Text in Hauptnavigation.
- Monospace für: Anlagen-IDs, Seriennummern, Zählerstände, Messwerte, Betriebsstunden, Datum in Tabellen. Zahlen rechtsbündig.
- Zeitzone `Europe/Berlin`. Prüffristen = Datum ohne Uhrzeit.
- Mandant auf jeder Ansicht sichtbar. Nach Mandantenwechsel offene Entwürfe verwerfen.
- Interaktive Elemente: `data-testid` nach Muster `bereich-element-aktion`.
- Zeitachse und Protokoll: Druckansicht ohne Sidebar, Statusfarben durch Text ersetzt, Anlagen-ID in Fußzeile.
