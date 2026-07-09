# Wartungsmanager

**Wartungsmanager ist eine Web-App für SHK-/Handwerksbetriebe, die wiederkehrende Wartungen an Kundenanlagen automatisch terminiert, Erinnerungen versendet und mobile Wartungsprotokolle mit Unterschrift und PDF erzeugt.**

## Stack

- Backend: ASP.NET Core (.NET 10 LTS), EF Core 10, PostgreSQL 16+ (Row-Level-Security für Mandantentrennung), Hangfire
- Frontend: Vite + React 19 + TypeScript + Tailwind
- Infra: Docker Compose, Caddy, Hetzner (Cloud-Server + Object Storage)

## Schnellstart (Dev)

```bash
docker compose up -d        # PostgreSQL + Mailpit
cd backend && dotnet run --project src/Wm.Api
cd frontend && npm install && npm run dev
```

Browser: http://localhost:5173 → zeigt API-Health-Status.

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
