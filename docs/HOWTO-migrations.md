# Migrations-Workflow

## Regeln
1. **Niemals** eine bereits gepushte Migration editieren — immer neue anlegen.
2. Jede neue Mandanten-Tabelle bekommt: `organization_id uuid NOT NULL` + RLS
   (Helper `enable_rls(tabelle)` aus 002_rls_infrastructure.sql aufrufen)
   + einen RLS-Isolationstest in db/tests/.
3. App verbindet sich IMMER als `wm_app` (nicht Owner!), Migrationen laufen als `wm_migrator`.

## Befehle (EF Core)
```bash
dotnet ef migrations add <Name> -p src/Wm.Infrastructure -s src/Wm.Api
dotnet ef database update      -p src/Wm.Infrastructure -s src/Wm.Api
dotnet ef migrations script    # SQL-Review vor Prod-Deploy
```

## Befehle (SQL-first, RLS-Schicht)
```bash
psql -U wm_migrator -d wartungsmanager -f db/migrations/00X_....sql
bash db/tests/run_tests.sh   # RLS-Isolationstests — müssen IMMER grün sein
```
