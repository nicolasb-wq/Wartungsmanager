# Schablone: neues Feature (etabliert mit Kunden-CRUD, AP 3.1)

Checkliste — Reihenfolge einhalten:
1. **SQL**: Tabelle in db/migrations/00X_*.sql, `organization_id` + `enable_rls('tabelle')`
   + GRANT an wm_app; bei Sonder-Sichtbarkeit (System-Daten) Katalog-Policy-Muster aus 003/006
2. **RLS-Test**: Isolationsfall in db/tests/ ergänzen (`bash db/tests/run_tests.sh` grün)
3. **Entity**: Klasse in Wm.Domain/<Modul>/, `ITenantEntity` implementieren, DbSet im WmDbContext
4. **Domänenlogik** (falls vorhanden): pure Funktion + Tests in Wm.Tests ZUERST
5. **DTO + Endpoint**: Request/Response-Records (nie Entities serialisieren!), Controller,
   Pagination von Anfang an
6. **Frontend**: Typen in src/api/types.ts, Funktion im Api-Interface (Mock + echt),
   Seite/Route, Vitest für Logik im Mock-Store
7. **NEXT.md** aktualisieren
