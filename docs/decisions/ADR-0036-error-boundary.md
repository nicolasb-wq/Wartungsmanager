# ADR-0036: Globaler React-ErrorBoundary (kein weißer Bildschirm)

Status: akzeptiert (2026-07-22).
Bezug: `src/components/ErrorBoundary.tsx`, `src/main.tsx` (umschließt die App).
Test: `ErrorBoundary.test.tsx` (jsdom). Neue devDependency: `jsdom`.

## Kontext
React lässt einen UNBEHANDELTEN Fehler in einer Render-/Lifecycle-Phase den ganzen
Komponentenbaum aushängen — der Nutzer sieht einen weißen Bildschirm. Für eine
mobile Feld-App (Monteur im Keller, wackliges Netz) ist das der schlechteste
Fehlermodus: keine Meldung, kein Ausweg, und im Zweifel Angst um schon Erfasstes.
React-Query-Fehler waren bereits pro Query abgefangen (isError-Zustände) — aber ein
echter Render-Throw hatte kein Netz darunter.

## Entscheidung
Ein klassischer `ErrorBoundary` (getDerivedStateFromError + componentDidCatch)
umschließt in `main.tsx` den gesamten Baum (inkl. QueryClient/Router/Auth). Bei einem
Render-Fehler zeigt er statt Weiß eine bedienbare Ausweichansicht (`role="alert"`):
- klare Meldung „Es ist ein Fehler aufgetreten",
- die **beruhigende** Zusicherung, dass noch nicht synchronisierte Daten lokal
  gespeichert bleiben (stimmt — Outbox in IndexedDB, ADR-0023/0033),
- „Erneut versuchen" (Boundary-State zurücksetzen) + „Neu laden" (harter Reload).
`componentDidCatch` loggt Fehler + Component-Stack in die Konsole (Diagnose).

## Begründung
- **Sicherheitsnetz, keine Fehlerkultur-Änderung.** Erwartbare Fehler (Netz, 4xx/5xx)
  behandeln weiterhin die Query-/Mutation-Zustände; der Boundary fängt nur das
  UNerwartete ab, damit ein einzelner Render-Bug nicht die ganze App tötet.
- **Bewusst weit oben.** Umschließt auch Provider-/Routing-Fehler; „Neu laden" ist
  immer ein verlässlicher Ausweg.
- **Ehrliche Zusicherung.** Der Hinweis auf lokal gesicherte Daten ist keine
  Beschwichtigung, sondern durch die Offline-Outboxen tatsächlich gedeckt.

## Konsequenzen / Grenzen
- **Fängt NICHT** Event-Handler-/async-Fehler (React-Boundary-Vertrag) — die decken
  die Query-Fehlerzustände ab. Auch nicht Fehler im Boundary selbst.
- **`jsdom` als devDependency** aufgenommen, um den Boundary mit einem ECHTEN
  Client-Render (react-dom/client + `act`) zu testen — `renderToStaticMarkup`
  (Legacy-SSR) wendet Error-Boundaries nicht an, hätte den Fang also nicht bewiesen.
  Öffnet zugleich die Tür für künftige echte Komponententests.
- **Bewiesen:** 3 Vitest (Kinder durchgereicht; Render-Throw → Ausweichansicht mit
  `role="alert"` + Buttons; getDerivedStateFromError setzt den Zustand), 128 Vitest
  gesamt, tsc + Build grün.
