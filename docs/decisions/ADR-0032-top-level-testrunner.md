# ADR-0032: Ein Top-Level-Testrunner über alle Ebenen

Status: akzeptiert (2026-07-22).
Bezug: `run-all-tests.sh` (Repo-Wurzel, neben `dev-up.sh`). Baut auf Seq-8
(`frontend/e2e/run-all-e2e.sh`) auf und schließt die Testgeschichte ab.

## Kontext
Nach Seq-8 gab es einen Sammel-Runner für die Browser-E2E, aber die übrigen Ebenen
(SQL-Suite, .NET-Integration, .NET-Unit, Typecheck, Vitest) mussten weiterhin
einzeln gestartet werden. Für einen verlässlichen Regressions-Check vor Übergabe
fehlte EIN Kommando mit EINEM Ergebnis.

## Entscheidung
`run-all-tests.sh` fährt alle sechs Ebenen seriell und meldet am Ende eine
Gesamt-Übersicht (grün/rot je Ebene, Gesamt-Exit):
1. **SQL-Suite** (`db/tests/run_tests.sh`) — RLS/Freeze/Dedup/DSGVO als `wm_app`.
2. **.NET-Integration** (`Wm.IntegrationTests`) — API+EF gegen echte DB.
3. **.NET-Unit** (`Wm.Tests`) — reine Domänenlogik.
4. **Frontend-Typecheck** (`tsc -b`).
5. **Vitest** — Frontend-Unit/Contract.
6. **Gesammelte E2E** (`frontend/e2e/run-all-e2e.sh`) — Browser, 3 Server-Profile.

`SKIP_E2E=1` überspringt die langsame Browser-Suite für schnelle Läufe.

## Begründung
- **Seriell mit Bedacht:** SQL-Suite, .NET-Integration und der E2E-Runner legen
  JEWEILS die DB `wartungsmanager` frisch an (DROP+CREATE) — parallel liefen sie sich
  gegenseitig die Datenbank weg. Die serielle Reihenfolge ist also kein Stilmittel,
  sondern korrekt erzwungen; jede Ebene startet aus einem sauberen Zustand.
- **Weiterlaufen statt Abbruch:** ein roter Schritt stoppt den Lauf nicht — die
  Übersicht zeigt ALLE Ausfälle auf einmal (schnellere Diagnose).

## Ergebnis (dieser Lauf)
Voller Durchlauf **GRÜN** über alle Ebenen: SQL-Suite, .NET-Integration (163),
.NET-Unit (197), Typecheck, Vitest (119), gesammelte E2E (10/10).

## Konsequenzen / Grenzen
- Der volle Lauf ist schwer (mehrere DB-Neuanlagen, API-Build, zwei Prod-Builds,
  10 Browser-Skripte) — `SKIP_E2E=1` für die schnelle Schleife.
- Voraussetzungen wie gehabt: laufender PostgreSQL, .NET-SDK, Node/Playwright/Chromium,
  `axe-core` (devDependency). `run-e2e.sh` (nur Kernpfad) bleibt als Smoke-Test.
