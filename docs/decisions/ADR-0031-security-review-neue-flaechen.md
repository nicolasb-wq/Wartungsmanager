# ADR-0031: Security-Review der neuen Flächen (Session-Increment)

Status: akzeptiert (2026-07-22).
Bezug: geprüfte Flächen dieser Session — `POST /customers/{id}/anonymize` (0025),
`GET /customers/{id}/export` (0029), `POST /tasks/{id}/reschedule` (0026), das
konfigurierbare Auth-Rate-Limit (0028) und die Audit-Redaktion (0030). Fix in
`TaskEndpoints.cs`; Test `TaskRescheduleTests.cs`.

## Kontext
Nach mehreren neuen Endpoints eine gezielte Sicherheitsdurchsicht: Auth-Gate,
Mandantentrennung (RLS), Injection, Rate-Limit, Datenabfluss.

## Befunde & Ergebnis

### 1) Terminierung ohne Techniker-Org-Prüfung — BEHOBEN (Hauptbefund)
`reschedule` (neu) und `bulk-schedule` (Altbestand, gleicher Pfad) setzten
`assigned_user_id` OHNE zu prüfen, dass der Techniker zur eigenen Org gehört —
anders als `bulk-assign`, das `TechnicianExistsAsync` nutzt. Zwei Risiken:
- **Cross-Org-Zuweisung:** `assigned_user_id` hat einen FK auf die GLOBALE
  `app_user`-Tabelle; ein erratener/fremder User-GUID wäre akzeptiert worden.
- **Terminkonflikt-Orakel:** der Überlappungs-Constraint
  `ex_task_technician_no_overlap` (017/020) ist NICHT org-partitioniert. Über einen
  fremden Techniker-GUID hätte ein Büro-Nutzer per „Konflikt ja/nein" die Belegung
  eines fremden Kalenders abfragen können (Cross-Tenant-Informationsleck).
**Fix:** beide Endpoints prüfen jeden Zieltechniker jetzt org-gescopet
(`TechnicianExistsAsync` läuft unter RLS auf `app_user`); unbekannt/fremd ⇒ 422,
bevor irgendein Slot/Constraint berührt wird. Belegt durch `TaskRescheduleTests`
(erfundener GUID ⇒ 422; ECHTER Techniker fremder Org ⇒ 422; Aufgabe bleibt
unverändert). Nebeneffekt: ein bisher möglicher 500 bei FK-Verletzung entfällt.

### 2) Anonymisierung (0025) — unauffällig
Admin-gated + auditiert; RLS scopet auf die Org (fremde Org ⇒ 404, getestet); der
Freeze-Bypass ist auf `current_user=wm_migrator` + `app.anonymizing` beschränkt und
für `wm_app` nicht fälschbar (SQL-Test G1); Aufruf parametrisiert (Guid).

### 3) Auskunft/Export (0029) — unauffällig
Admin-gated + auditiert; Assembly unter RLS (fremde Org ⇒ 404, Techniker ⇒ 403,
getestet); EF-LINQ (parametrisiert, `Contains`→IN); API-Auth per Bearer-Header
⇒ kein CSRF (der HttpOnly-Cookie trägt nur den Refresh-Token, nicht den Zugriff auf
diese Endpoints); Unterschrift/Fotos nur als Metadaten im JSON.

### 4) Audit-Redaktion (0030) — unauffällig
UPDATE nur im Bypass-Fenster (Policy `audit_redact_on_anonymize` = org + DEFINER);
`wm_app` bleibt ohne UPDATE-Privileg und ohne Policy-Treffer (SQL-Test G5).

### 5) Konfigurierbares Rate-Limit (0028) — akzeptiert
`RateLimiting:AuthIp/AuthEmailPermitLimit` haben die Prod-Werte (30/8) als Default;
Hochsetzen erfordert Deployment-Config (gleiche Vertrauensstufe wie andere Secrets)
und ist als „nicht in Prod durchreichen" dokumentiert. Kein eigenständiges Risiko.

## Konsequenzen
- Der Terminierungs-Pfad ist jetzt durchgängig org-validiert (Einzel + Batch).
- Grundsatz bestätigt: `assigned_user_id`/`app_user`-FKs sind global — jede
  Zuweisung fremder Nutzer-IDs MUSS org-gescopet vorvalidiert werden, weil die FK
  allein die Mandantengrenze nicht zieht. Für künftige Zuweisungs-Endpoints beachten.
