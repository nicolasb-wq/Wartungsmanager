# ADR-0002: SQL-first für RLS-kritische Migrationen

Datum: 2026-07-07 · Status: Akzeptiert

## Kontext
RLS-Policies, DB-Rollen (wm_migrator/wm_app), FORCE ROW LEVEL SECURITY und
DEFAULT PRIVILEGES sind reines PostgreSQL-DDL, das EF-Core-Migrationen ohnehin
nur via migrationBuilder.Sql() transportieren würden.

## Entscheidung
Sicherheitskritisches DDL liegt als nummerierte SQL-Dateien in db/migrations/
und wird von EF-Migrationen per migrationBuilder.Sql(File.ReadAllText(...))
bzw. im Deploy-Skript eingespielt. Die SQL-Dateien sind damit unabhängig von
EF testbar (db/tests/*.sql gegen echte PG) — genau der "wichtigste Test des
Projekts" aus AP 1.2.

## Konsequenzen
+ RLS ist ohne .NET-Toolchain verifizierbar (CI-Job: nur psql nötig)
+ Review der Sicherheitsschicht = Review von purem SQL
- Zwei Orte für Schema-Änderungen (EF-Entity + SQL) → Checkliste in HOWTO-migrations.md
