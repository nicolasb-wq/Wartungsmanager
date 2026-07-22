# ADR-0027: Accessibility-Pass (WCAG 2.1 AA, automatisiert geprüft)

Status: akzeptiert (2026-07-22).
Bezug: `index.css` (Fokus-Ring, Skip-Link, kontrasttaugliche Farb-Tokens),
`App.tsx` (Skip-Link, benannte Navigations-Landmarks, `main`-Landmark,
`aria-pressed` am Theme-Umschalter), Formular-Labels in `Aufgaben.tsx`,
`Einstellungen.tsx`, `Verkaufschancen.tsx`, `UnterschriftCanvas.tsx`. Proof:
`e2e/a11y-e2e.mjs` (axe-core, hell + dunkel). Neue devDependency: `axe-core`.

## Kontext
Die App war funktional vollständig, aber nie systematisch auf Barrierefreiheit
geprüft. Ein Pass sollte die häufigsten, nachweisbaren Blocker beseitigen —
Tastatur-Bedienbarkeit, Landmarks/Struktur, Formular-Benennung und Farbkontrast —
und das Ergebnis gegen einen objektiven Maßstab absichern statt „sieht gut aus".

## Entscheidung
1. **Automatisierter Maßstab: axe-core (WCAG 2.1 A/AA) im echten Browser.**
   `e2e/a11y-e2e.mjs` lädt den Mock-Build (auto-angemeldet, kein Backend nötig),
   navigiert die 7 Hauptansichten + Kundenakte + Anmeldeseite und lässt axe-core mit
   dem Regelsatz `wcag2a/wcag2aa/wcag21a/wcag21aa` laufen. Der Gate blockiert bei
   Verstößen der Schwere **serious/critical**. Der Scan läuft in BEIDEN Farbschemata
   (hell + dunkel) — der Dunkelmodus hat eine eigene Token-Palette.
2. **Tastatur-Fokus durchgängig sichtbar.** Ein globaler `:focus-visible`-Ring
   (Akzentfarbe, 2px Offset) — nur `:focus-visible`, damit Mausklicks keinen Ring
   erzeugen, Tastatur/AT aber immer.
3. **Skip-Link.** Erste Tab-Station jeder Seite springt an `#hauptinhalt`
   (`<main tabIndex=-1>`), damit Tastaturnutzer die Navigation überspringen.
4. **Benannte Landmarks.** Sidebar- und Bottom-Tab-Navigation erhalten je ein
   `aria-label` („Hauptnavigation" / „Hauptnavigation (mobil)"); `main` ist Landmark.
5. **Formular-Benennung.** Jedes Bedienelement bekommt einen zugänglichen Namen —
   Filter-Selects/-Inputs (Aufgaben), Rollen-Select (Einstellungen), Status-Select
   (Verkaufschancen) per `aria-label`; die Unterschrift ist als `role="img"` mit
   sprechendem `aria-label` (leer / erfasst) ausgezeichnet.
6. **Kontrasttaugliche Farb-Tokens (≥4.5:1).** Die Marken-/Ampelfarben trugen als
   kleiner Text zu wenig Kontrast. Angepasst (beide Modi getrennt):
   - Hell: Akzent `#e8611c → #c2410c` (5.18:1), Warn `#c98a06 → #8a6a00`,
     OK `#2e8b46 → #217a3b`; Überfällig `#c23b2e` blieb (5.31:1).
   - Dunkel: der Akzent ist HELLER (gut als Text auf dunklem Grund) — daher trägt
     eine gefüllte Akzentfläche jetzt DUNKLE Schrift (`--color-accent-ink` dunkel),
     statt weißer (weiß auf `#f0742f` war nur 2.89:1). Überfällig `#e05a4c → #f0685a`
     für ≥4.5:1 auf der dunklen Fläche.

## Begründung
- **Ein Akzent kann im Dunkelmodus nicht beides:** weiße Schrift AUF dem Akzent
  UND Akzent ALS Text auf dunklem Grund verlangen entgegengesetzte Helligkeiten
  (rechnerisch unvereinbar). Lösung ist nicht ein dritter Farbwert, sondern die
  passende INK-Farbe je Modus: heller Akzent ⇒ dunkle Schrift darauf.
- **Objektiver Nachweis statt Bauchgefühl:** der Gate ist reproduzierbar und
  verhindert Regressionen (neue Seite/Farbe, die den Kontrast bricht, fällt auf).

## Konsequenzen / Grenzen
- axe-core findet ~30–50 % der WCAG-Probleme automatisch — kein Ersatz für einen
  manuellen Test mit Screenreader/Tastatur. Der Pass deckt die maschinell prüfbaren
  Blocker (Kontrast, Namen, Landmarks, Rollen) verlässlich ab; Feinheiten wie
  Fokus-Reihenfolge in Dialogen oder sinnvolle Live-Region-Ansagen bleiben eine
  fortlaufende Aufgabe.
- Geprüft sind die 9 Kern-Ansichten in beiden Farbschemata; die Protokoll-Seite
  (Signatur-Canvas) wurde manuell mit `aria-label` versehen, aber nicht in den
  automatischen Scan aufgenommen (bräuchte einen live gestarteten Protokoll-Zustand).
- `axe-core` ist als devDependency deklariert; der Scan läuft über den Mock-Build
  (`e2e/a11y-e2e.mjs`), nicht im CI-Pflichtpfad — die Einbindung in die gesammelte
  Regressions-Suite erfolgt in Seq-8.

## Nachtrag (Seq-11): Protokoll-Seite + modale Dialoge
Die in den Grenzen genannten offenen Punkte sind jetzt geschlossen:
- **Protokoll-Seite im Scan:** `e2e/a11y-e2e.mjs` startet im Mock-Build über
  „Aufgaben → Wartung starten" ein Protokoll und scannt die Checkliste — 0
  serious/critical (hell + dunkel).
- **Modale Dialoge zugänglich:** ein wiederverwendbarer Hook `useModalA11y`
  (`src/lib/useModalA11y.ts`) gibt `MangelDialog` und `AbschlussDialog` eine echte
  Dialog-Semantik: `role="dialog"` + `aria-modal` + `aria-labelledby`, eine
  **Fokus-Falle** (Tab bleibt im Dialog), **Escape** schließt, und der Fokus **kehrt
  beim Schließen zum auslösenden Element zurück**. Der Mangel-Dialog wird im
  Scan mitgeprüft (über „! Mangel") — 0 serious/critical.
