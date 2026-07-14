# ADR-0010: API-Container = self-contained .NET auf dem Playwright-Image

Status: akzeptiert (2026-07-14, D1) · Bezug: deploy/Dockerfile.api

## Kontext
Das API-Image muss zwei Laufzeiten vereinen: **.NET 10** (die App) und **Node +
Chromium + System-Libs** (PDF-Rendering über render-pdf.mjs, C2/ADR-0006). Die
naheliegende Basis `mcr.microsoft.com/dotnet/aspnet:10.0` hat kein Node/Chromium;
Chromium samt ~50 System-Abhängigkeiten sauber nachzuinstallieren ist fehleranfällig
und bei jedem Base-Update neu zu pflegen.

## Entscheidung
**Zwei-Stufen-Build, beide Basen von `mcr.microsoft.com`:**

1. **Build:** `mcr.microsoft.com/dotnet/sdk:10.0` → `dotnet publish -r linux-x64
   --self-contained true`. Ergebnis: die App bringt ihre .NET-Runtime selbst mit.
2. **Runtime:** `mcr.microsoft.com/playwright:v1.56.1-noble` (Node + Chromium +
   alle Libs, von Microsoft versioniert gepflegt). Dort nur noch das
   `playwright`-npm-Paket installieren (Version = Image-Tag); die Browser liegen
   fertig unter `/ms-playwright`. Kein .NET im Runtime-Image nötig.

Der Chromium-Pfad wird beim Start per Glob aufgelöst (`api-entrypoint.sh`), damit
ein Browser-Build-Wechsel zwischen Playwright-Versionen nicht bricht. Prozess läuft
als `pwuser` (non-root, bringt das Image mit).

## Begründung
- **Weniger bewegliche Teile:** Chromium + Deps kommen aus einem gepflegten,
  versionierten Microsoft-Image statt aus handgeschriebenen `apt`-Zeilen.
- **Nur eine Registry:** `mcr.microsoft.com` ist erreichbar, wo Docker Hub evtl.
  nicht ist (u. a. in dieser Sandbox verifiziert). Die App-Basis hängt an keiner
  Docker-Hub-Verfügbarkeit. (postgres/caddy bleiben Docker-Hub-Standardimages —
  das ist für den Zielserver in Ordnung.)
- **Self-contained** entkoppelt App- und Image-Lebenszyklus: das Runtime-Image
  braucht kein passendes .NET, ein .NET-Patch ist ein reiner Rebuild.
- **Versionskopplung Playwright:** `deploy/api.package.json` pinnt `playwright`
  exakt auf den Image-Tag (1.56.1) — dieselbe Version wie im C2-Renderer, kein
  Protokoll-Mismatch zwischen npm-Paket und vorinstalliertem Browser.

## Konsequenzen
- Image ist groß (~4 GB, Chromium dominiert). Für ein SaaS-Backend akzeptabel;
  bei Bedarf später `chromium_headless_shell` statt Full-Chromium prüfen.
- Neue Playwright-Version = zwei Stellen gleichziehen: Image-Tag in
  `Dockerfile.api` UND Pin in `api.package.json` (bewusst explizit).
- Verifiziert (Sandbox): Build aus MCR grün, PDF-Render im Container grün, voller
  C5-Kernpfad grün gegen den containerisierten API. Siehe `deploy/README.md`.
