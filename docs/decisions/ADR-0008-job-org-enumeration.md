# ADR-0008: Org-übergreifende Job-Iteration ohne pauschalen RLS-Bypass

Status: akzeptiert (2026-07-13, B7) · Bezug: Migration 013

## Kontext
Die nächtlichen Jobs (Task-Generierung, Reminder, Wochen-Digest) müssen ALLE
Organisationen durchlaufen und die Arbeit je Org im Tenant-Scope erledigen.
`organization` ist aber `FORCE ROW LEVEL SECURITY` (Migration 003) — selbst der
Tabellen-Owner unterliegt den Policies, `wm_app` sieht nur die eigene Org. Der
Job braucht die vollständige Org-Liste, ohne die Mandantentrennung der
eigentlichen Arbeit aufzuweichen.

## Entscheidung
**Keine BYPASSRLS-Rolle, kein „alle Orgs"-GUC.** Stattdessen zwei Bausteine:

1. **Rollenspezifische Lese-Policy** (Migration 013):
   `CREATE POLICY org_job_read ON organization FOR SELECT TO wm_migrator USING (true);`
   Nur der Migrator (der die Jobs die Org-Liste beschafft) darf alle Orgs LESEN.
   `wm_app` bleibt unberührt auf `tenant_isolation` beschränkt.
2. **Getrennte Verbindungen:** Der `OrgEnumerator` nutzt die **Migrator**-
   Verbindung nur für `SELECT id FROM organization`. Die eigentliche Job-Arbeit
   läuft je Org als **wm_app** im Tenant-Scope (`TenantScopeRunner` setzt den
   RLS-GUC pro Iteration) — RLS bleibt für alle Mandantendaten aktiv.

Der Enumerator setzt vor dem SELECT eine Dummy-Org (`00000000-…`) als
`app.current_org`, damit die für alle Rollen geltende `tenant_isolation`-Policy
nicht am fehlenden GUC scheitert, sondern sauber `false` liefert (die
`org_job_read`-Policy greift per OR).

## Begründung
- **Kein Kollateralschaden.** Eine `BYPASSRLS`-Rolle für den ganzen Job würde die
  Mandantentrennung der Arbeit selbst aufheben (Reminder für Org A könnte Org B
  sehen). Die Trennung Enumeration (migrator, nur IDs) ↔ Arbeit (wm_app, RLS)
  hält die Isolation intakt.
- **Minimale Angriffsfläche.** Die Policy gibt nur LESE-Zugriff auf `organization`
  (Metadaten, keine Kundendaten) und nur der Migrator-Rolle, die sich ohnehin
  nie aus der App-Request-Pipeline verbindet.
- **Konsistent mit dem Projekt.** Gleiche Philosophie wie die GUC-Lookup-Policies
  bei Feed (010) und Login (011): kontrollierte, eng begrenzte Ausnahmen statt
  globaler Bypass.

## Konsequenzen
- Der Deploy braucht die Migrator-Verbindung auch zur Laufzeit (nur für die
  Org-Enumeration der Jobs) — die App-Requests laufen weiter ausschließlich als
  wm_app.
- Hangfire hängt nur den Cron an die `MaintenanceJobs`-Methoden; die
  Orchestrierung (Iteration, Fehler-Isolation je Org) ist framework-frei
  testbar und in `MaintenanceJobsTests` gegen echtes PostgreSQL bewiesen.
