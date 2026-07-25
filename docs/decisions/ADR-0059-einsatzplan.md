# ADR-0059: Einsatzplan „wer hat wann was" (C4)

Status: akzeptiert (2026-07-23, Nutzerwahl „umschaltbar Woche/Tag" + „Nicht-zugewiesen-Zeile").
Bezug: `frontend/src/lib/dispatch.ts` (reine Logik), `frontend/src/pages/Einsatzplan.tsx`,
`App.tsx` (Nav/Route). **Rein Frontend — kein Backend, kein neuer Endpunkt, keine Schema-
Änderung.** Schließt Block C (C1–C4) ab.

## Kontext
Dem Büro fehlte ein Dispo-Überblick: Wer ist wann wo? Die Techniker-Seite (④a) zeigt
Auslastung je Techniker, aber keinen Tages-/Wochen-Kalender über alle Techniker hinweg. C4
liefert genau das — und braucht dafür **keine neuen Daten**: `tasksApi.list()` enthält je
Aufgabe bereits `technicianId`, `scheduledStart/End`, Kunde, Anlage, Ort; `technicians()`
liefert die Namen. Beide sind über den Read-Cache offline verfügbar.

## Entscheidung
Eine Büro-Seite **Einsatzplan** (office-only, wie „Techniker"), die aus den vorhandenen
Aufgaben ein Raster **Techniker × Tage** baut:
- **Umschaltbar Woche/Tag** (Nutzerwahl): Woche = Mo–So-Tabelle (Zeilen Techniker, Spalten
  Tage), Tag = eine Spalte mit Karten je Techniker. Navigation ← / Heute / → (Woche ±7 Tage,
  Tag ±1); der heutige Tag ist in der Wochentabelle hervorgehoben.
- **„Nicht zugewiesen"-Zeile** (Nutzerwahl): terminierte Aufgaben ohne (oder mit unbekanntem/
  deaktiviertem) Techniker sammeln sich in einer eigenen Zeile — erscheint NUR, wenn belegt.
  Aktive Techniker erscheinen immer (auch leer ⇒ „frei" sichtbar).
- Es zählen nur Aufgaben mit Slot UND terminlich relevantem Status
  (scheduled/confirmed/in_progress/completed/failed); due/postponed ohne Termin und
  storniert bleiben draußen. Termine je Tag sind nach Uhrzeit sortiert.

Die Rasterlogik liegt rein in `lib/dispatch.ts` (`startOfWeekMonday`/`addDays`/`dayKey`/
`buildBoard`), damit sie **ohne DOM unit-testbar** ist; die Seite ist nur Darstellung +
Zustand (Modus, Anker-Datum) und liest über `cachedTaskList`/`cachedTechnicians`
(`networkMode: 'always'`, offline-tauglich).

## Begründung
- **Kein Backend nötig** — die Daten sind vollständig da. Eine reine Sicht ist der kleinste,
  risikoärmste Weg und bleibt offline nutzbar (Read-Cache).
- **Reine, testbare Logik.** Gruppierung/Sortierung/„Nicht zugewiesen" stecken in einer
  Funktion mit Unit-Tests; die TZ-Fallen (Tag aus Zeitpunkt) sind an EINER Stelle gekapselt
  (lokale Datumssicht).
- **Umschaltbar** trifft beide Bedürfnisse: Wochenüberblick fürs Planen, Tagesdetail fürs
  konkrete Abarbeiten.

## Konsequenzen / Grenzen (ehrlich)
- **Nur-lesen** — der Plan zeigt, ändert aber (noch) nichts; Umterminieren/Zuweisen bleibt in
  „Aufgaben". Drag-&-Drop-Disposition wäre ein größerer Folgeschritt.
- **Tag-Zuordnung nach lokaler Zeit** des Betrachters (wie der Rest der App). Termine über
  Mitternacht/Zeitzonen hinweg sind für diesen Betrieb kein Thema.
- Der Plan lädt die volle Aufgabenliste und filtert im Client aufs Fenster — für die
  Betriebsgröße unkritisch; bei sehr vielen Aufgaben wäre ein Datums-Query der nächste Schritt.

## Test-Nachweis (real ausgeführt)
- **Vitest** (`lib/__tests__/dispatch.test.ts`, 4): `startOfWeekMonday` (Montag der Woche),
  `buildBoard` (Gruppierung je Techniker+Tag, Sortierung nach Uhrzeit, „Nicht zugewiesen" nur
  bei Inhalt, leere Techniker sichtbar, unbekannter Techniker ⇒ „Nicht zugewiesen") → **179
  Vitest** grün.
- **Playwright-Smoke** (Mock-Build): /einsatzplan rendert Überschrift + Wochenraster mit
  Techniker-Zeile (K. Meyer), Umschalter Woche/Tag funktioniert (aria-pressed), ←/Heute/→
  ohne Fehler. tsc + Build grün.
