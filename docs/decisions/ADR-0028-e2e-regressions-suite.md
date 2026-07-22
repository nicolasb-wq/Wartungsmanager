# ADR-0028: Gesammelte E2E-Regressions-Suite (ein Runner, drei Server-Profile)

Status: akzeptiert (2026-07-22).
Bezug: `frontend/e2e/run-all-e2e.sh` (neuer Orchestrator); Flake-/Bug-Fixes in
`offline-e2e.mjs`, `offline-browse-e2e.mjs`, `kernpfad.mjs`; konfigurierbares
Auth-Rate-Limit in `Program.cs`. Bisher lief nur `run-e2e.sh` (Kernpfad allein).

## Kontext
Über die Ausbaustufen sind 10 Browser-E2E-Skripte entstanden (Kernpfad, mehrere
Offline-Szenarien, Foto online/offline, Web-Offline-Reload, Accessibility-Scan).
Sie wurden bislang einzeln und von Hand gefahren — es fehlte ein Lauf, der ALLE
gemeinsam ausführt und EIN Ergebnis liefert. Die Skripte haben unterschiedliche
Voraussetzungen, was ein naives „for f in *.mjs" verhindert.

## Entscheidung
Ein Orchestrator `run-all-e2e.sh` fährt die Suite in DREI Server-Profilen gegen
EINE frische DB + API und meldet am Ende eine Übersicht (grün/rot je Skript,
Gesamt-Exit):
- **A) Vite-Dev :5173 (real-Modus)** — Kernpfad + Online/Offline-Slices (8 Skripte).
- **B) Vite-Preview :4173 (real-Build + Service Worker)** — Web-Offline-Reload
  (braucht den echten SW-Cache aus `dist`, nicht den Dev-Server).
- **C) Vite-Preview :4173 (Mock-Build)** — Accessibility-Scan (axe-core, kein Backend).

Jedes Profil hat einen eigenen Server-Lebenszyklus; `FILTER=<teilstring>` grenzt auf
einzelne Skripte ein. Der Runner baut die API einmal, migriert eine frische DB und
räumt per `trap` alle Prozesse ab.

## Dabei behobene echte Fehler (kein Übertünchen)
1. **`offline-e2e`: hartkodierte IndexedDB-Version.** Der Test öffnete
   `indexedDB.open('wm-offline', 1)`, doch die Offline-DB wuchs über die Stufen auf
   v5 — Öffnen mit KLEINERER Version wirft `VersionError` (⇒ das Read gab -1). Fix:
   OHNE Version öffnen (aktuelle Version).
2. **`offline-browse`: Race gegen den asynchronen Read-Cache.** Der Read-Through-
   Cache schreibt fire-and-forget nach dem Fetch; ein einzelner Schnappschuss direkt
   nach der Navigation verfehlte das Schreibfenster (nichtdeterministisch -1). Fix:
   kurzes Poll (bis ≥1 oder Timeout) statt Einzel-Read.
3. **`kernpfad`: Mess-Punkt-Gate.** „✓ OK" ist bei Messpunkten gesperrt, bis ein
   gültiger Messwert steht (Protokoll-UX: kein Haken ohne Beleg). Der Kernpfad füllt
   jetzt zuerst alle „Messwert"-Felder, dann die Haken.
4. **429 im Batch: Auth-Rate-Limit.** Die gesammelte Suite feuert ~10 Registrierungen/
   Logins von EINER Quell-IP in Minuten und lief in das IP-Limit (30/min, Item-3).
   Die Permit-Limits sind jetzt konfigurierbar (`RateLimiting:AuthIpPermitLimit` /
   `:AuthEmailPermitLimit`) — **Defaults unverändert = Produktionswerte**; nur die
   Test-Instanz setzt sie über Umgebungsvariablen hoch. Das Rate-Limiting selbst
   bleibt scharf; die Prod-Härtung (ADR aus Item-3) ist unberührt.

## Begründung
- **Ein Ergebnis, echte Server:** die Suite testet gegen laufende API + gebaute
  Frontends (inkl. Service Worker), nicht gegen Mocks — sie ist die Regressions-
  Absicherung des ganzen Durchstichs.
- **Fixes statt Skip:** jeder rote Lauf wurde bis zur Ursache verfolgt und behoben
  (stale Introspektion, Race, UX-Gate, Rate-Limit) — kein Test wurde stummgeschaltet.

## Konsequenzen / Grenzen
- Der Lauf ist schwer (API-Build + Dev-Server + 2 Prod-Builds + 10 Browser-Skripte,
  ~einige Minuten). Für schnelle lokale Iteration gibt es `FILTER=`.
- Voraussetzung wie gehabt: laufender PostgreSQL, global installiertes Playwright,
  vorinstalliertes Chromium (`/opt/pw-browsers/chromium`), `axe-core` (devDependency).
- `run-e2e.sh` (nur Kernpfad) bleibt als schneller Smoke-Test bestehen.
