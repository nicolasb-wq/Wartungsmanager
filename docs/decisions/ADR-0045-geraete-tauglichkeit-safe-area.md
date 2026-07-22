# ADR-0045: Geräte-Tauglichkeit — Safe-Area & responsive Shell (Computer / Tablet / Handy)

Status: akzeptiert (2026-07-22).
Bezug: `index.css` (Safe-Area-Utilities), `App.tsx` (Shell), `index.html`
(`viewport-fit=cover`, bereits gesetzt). Test: `e2e/responsive-e2e.mjs`.

## Kontext
Die App muss auf **Computer, Tablet und Handy** gleichermaßen funktionieren — im Browser,
als installierte PWA und in der nativen Capacitor-Hülle (Android jetzt, iOS folgt in
ADR-0046). Die Shell schaltet bereits bei `md` (768 px) zwischen Seiten-Sidebar
(Tablet/Desktop) und Bottom-Tabs (Handy). Eine echte Lücke: `viewport-fit=cover` war
gesetzt, aber **nichts nutzte `env(safe-area-inset-*)`** — die fixierten Bottom-Tabs lagen
auf Geräten mit Home-Indicator/Notch (iPhone, viele Tablets) unter der System-UI, und
Inhalt konnte hinter Statusleiste/Indicator verschwinden.

## Entscheidung
Safe-Area-Insets in der Shell verankern, ohne das Basis-Padding zu verlieren (via
`calc()`), und die responsive Umschaltung durch einen E2E über drei Viewport-Klassen
absichern:
- **Sidebar** (`.shell-sidebar`): oben/links `calc(0.75rem + env(...))` — Notch im
  Querformat, Statusleiste.
- **Bottom-Tabs** (`.shell-tabs`): unten/links/rechts `env(...)` — Home-Indicator.
- **Hauptinhalt** (`.shell-main`, nur < md): unten `calc(5rem + env(inset-bottom))` hält
  die Tabs frei, oben/seitlich `calc(1rem + env(...))`.

`env(...)` ist auf Geräten **ohne** Insets 0 — Desktop/normale Tablets sehen also keine
Änderung; nur notched Geräte/native Hülle profitieren.

## Begründung
- **Ein Breakpoint, klare Rollen.** `md` (768 px) trennt sauber: iPad-Hochformat (~820 px)
  und Desktop bekommen die Sidebar (Platz sinnvoll genutzt), Handys die Daumen-nahe
  Bottom-Navigation. Kein drittes „Tablet-Layout" nötig — der E2E beweist beide Zustände.
- **`calc()` statt Override.** Plain-Klassen, die `padding-top` allein setzen, würden das
  Tailwind-Shorthand (`p-3`) auf 0 ziehen, wo kein Inset existiert. `calc(base + env)`
  bewahrt das Basis-Padding überall.
- **Kein horizontaler Overflow.** Der häufigste „auf dem Tablet kaputt"-Fehler; der E2E
  misst `scrollWidth − clientWidth` auf jeder Größe und lässt > 1 px nicht durch.

## Konsequenzen / Grenzen
- **Nur Shell abgesichert.** Anmelde-/Ladeansicht liegen außerhalb der Shell; sie sind
  zentriert und unkritisch, tragen aber (noch) keine Safe-Area-Polster — bewusst
  belassen, da dort kein fixiertes UI am Rand klebt.
- **env() nicht in Headless-Pixeln prüfbar.** Der Browser liefert keine echten Insets; die
  Absicherung ist zweistufig — der Build enthält die vier `env(safe-area-inset-*)`-Regeln
  (verifiziert), und der responsive E2E prüft Layout-Umschaltung + Overflow.
- **Bewiesen:** Browser-E2E `responsive-e2e` (Handy 390 / Tablet 820 / Desktop 1280): je
  Größe korrekte Nav (Sidebar vs. Bottom-Tabs) + kein horizontaler Overflow (Δ=0 px);
  Build enthält alle vier Safe-Area-Insets; 143 Vitest, tsc + Build grün, axe-Pass grün.
