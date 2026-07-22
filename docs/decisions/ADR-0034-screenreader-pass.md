# ADR-0034: Screenreader-/Tastatur-Durchgang der Kernflows

Status: akzeptiert (2026-07-22). Ergänzt den automatischen Pass (ADR-0027) um die
Dinge, die axe-core NICHT prüft.
Bezug: `Protokoll.tsx` (aria-pressed + Gruppen-Labels + Mangel-Textarea-Label),
`App.tsx`/`Protokoll.tsx`/`Kunden.tsx`/`KundenDetail.tsx`/`Einstellungen.tsx`
(Lade-/Erfolgs-Zustände als Live-Regions).

## Kontext
axe-core deckt Struktur (Kontrast, Namen, Landmarks, Rollen) ab — nicht aber, ob
DYNAMISCHE Zustände für Screenreader hörbar sind und ob Auswahl-Zustände von
Buttons angesagt werden. Ein manueller Durchgang der Kernflows (Anmelden, Kundenakte,
Aufgaben, Protokoll+Unterschrift+Abschluss, Einstellungen) suchte genau diese Lücken.

## Befunde & Fixes
1. **Umschalt-Buttons ohne Zustandsansage.** Ergebnis (`✓ OK` / `! Mangel` / `n. a.`)
   und Schweregrad (`gering`/`mittel`/`hoch`) zeigten die Auswahl NUR per Farbe — für
   Screenreader unsichtbar. Jetzt `aria-pressed` je Button + ein `role="group"` mit
   sprechendem Label (`Ergebnis für <Prüfpunkt>` bzw. `Schweregrad`). Laufzeit belegt:
   `aria-pressed` springt beim Klick von `false` auf `true`.
2. **Lade- und Erfolgs-Zustände stumm.** „Lädt …"-Platzhalter (App-Boot, Protokoll,
   Kunden, Kundenakte, Einstellungen) und die „Gespeichert ✓"-Bestätigung waren keine
   Live-Regions ⇒ Screenreader sagten den Wechsel nicht an. Jetzt `role="status"`.
3. **Mangel-Textarea nur mit Placeholder.** Ein Placeholder ist kein Label; die
   Mangelbeschreibung trägt jetzt ein `aria-label`.

Bereits gut (bestätigt, nicht geändert): der Protokoll-`SyncBanner` nutzt schon
`role="alert"`/`role="status"`; Formularfehler durchgängig `role="alert"`; alle
interaktiven Elemente sind native `button`/`input`/`a` (voll tastaturbedienbar);
Fokus-Falle/Escape/Rückgabe in Dialogen (ADR-0027 Nachtrag) und der Skip-Link
(ADR-0027) sind vorhanden.

## Begründung
- **Zustand hörbar = bedienbar.** Ohne `aria-pressed` weiß ein Screenreader-Nutzer im
  Protokoll nicht, welches Ergebnis gesetzt ist — die Kern-Interaktion der Feldarbeit.
- **`role="status"` statt Sonderlösung.** Die höfliche Live-Region (nicht `alert`)
  passt für Lade-/Erfolgsmeldungen: angesagt, aber nicht unterbrechend.

## Konsequenzen / Grenzen
- Ein echter Screenreader-Test (NVDA/VoiceOver/TalkBack) durch einen Menschen bleibt
  wünschenswert — dieser Durchgang war code-basiert (Semantik + Laufzeit-Attribute),
  kein Hörtest. Die maschinell prüfbaren und die per DOM verifizierbaren Punkte sind
  abgedeckt; Feinheiten der tatsächlichen Sprachausgabe (Formulierung, Reihenfolge im
  Lesefluss) sind damit nicht abschließend bewertet.
- Der automatische axe-Pass (11 Ansichten × hell+dunkel) bleibt grün.
