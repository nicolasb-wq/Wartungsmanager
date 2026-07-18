# Wartungsmanager

**Wartungsmanager ist eine Web-App für SHK-/Handwerksbetriebe, die wiederkehrende Wartungen an Kundenanlagen automatisch terminiert, Erinnerungen versendet und mobile Wartungsprotokolle mit Unterschrift und PDF erzeugt.**

## Stack

- Backend: ASP.NET Core (.NET 10 LTS), EF Core 10, PostgreSQL 16+ (Row-Level-Security für Mandantentrennung), Hangfire
- Frontend: Vite + React 19 + TypeScript + Tailwind
- Infra: Docker Compose, Caddy, Hetzner (Cloud-Server + Object Storage)

## Schnellstart (Dev)

```bash
./dev-up.sh        # PostgreSQL (+Mailpit) + Migrationen + API (:5000) + Frontend (:5173)
```

Ein Befehl bringt die ganze Umgebung hoch: er nutzt eine laufende PostgreSQL-
Instanz oder startet sie via `docker compose`, wendet die Migrationen an (getrackt,
derselbe Pfad wie in Produktion — `deploy/migrate.sh`) und startet API + Frontend
im Hintergrund (Logs unter `.dev/`). Stoppen: `./dev-down.sh`.
Frisch aufsetzen (DB neu): `./dev-up.sh --recreate-db`. Nur Infrastruktur:
`./dev-up.sh --infra-only`. Details siehe `docs/decisions/ADR-0013`.

Browser: http://localhost:5173 (Frontend, real-Modus) · http://localhost:8025
(Mailpit — abgefangene E-Mails) · http://localhost:5000/health (API).

Manuell (falls gewünscht) geht weiterhin:

```bash
cd backend && ASPNETCORE_URLS=http://localhost:5000 dotnet run --project src/Wm.Api
cd frontend && npm install && VITE_API_MODE=real npm run dev
```

## Projektnavigation

| Wo | Was |
|---|---|
| `NEXT.md` | Session-Übergabe: nächster Schritt, offene Punkte |
| `docs/decisions/` | Architecture Decision Records (ADR) |
| `docs/HOWTO-migrations.md` | Migrations-Workflow |
| `db/migrations/` | SQL-Migrationen (inkl. RLS-Setup) |
| `db/tests/` | RLS-Isolationstests (psql-Skripte) |
| `backend/src/Wm.Domain` | Entities + Kernlogik (keine Abhängigkeiten) |

## Der wichtigste Test des Projekts

`db/tests/rls_isolation_test.sql` beweist, dass Org A niemals Daten von Org B lesen kann — auch nicht per Raw-SQL. Dieser Test bleibt für immer in der Suite (siehe Umsetzungsplan AP 1.2).
