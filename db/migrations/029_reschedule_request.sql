-- 029_reschedule_request.sql
-- ADR-0049 — Kunde verschiebt seinen Termin ONLINE ohne Login (Etappe ②).
-- Der Kunde klickt einen signierten Token-Link (RescheduleToken, HMAC über task_id)
-- und trägt einen Wunschtermin ein. SICHER wie der ICS-Feed (Migration 010):
--  * kein Login → der öffentliche Endpoint trägt die Sicherheitslast (HMAC-Prüfung),
--  * eine RLS-Lookup-Policy gibt GENAU die eine Aufgabe frei, deren id im
--    transaktionslokalen GUC app.reschedule_task steht (org-übergreifende Erst-Suche;
--    danach leitet der Adapter den Tenant-Scope aus der Org der Aufgabe ab).
--
-- Der Wunsch ist bewusst NUR ein REQUEST (kein direktes Umbuchen): das Büro bestätigt
-- ihn mit den bestehenden Terminierungs-Werkzeugen. So entsteht über den login-losen
-- Pfad kein Doppel-Buchungs-/Konflikt-Risiko an der Kern-Planung.

ALTER TABLE maintenance_task
    ADD COLUMN customer_requested_date date,
    ADD COLUMN customer_requested_at   timestamptz;

-- Login-lose Erst-Suche der EINEN Aufgabe (Muster: feed_user_lookup, Migration 010).
-- Nur SELECT; die spätere Aktualisierung läuft im normalen Tenant-Scope (den der
-- Adapter aus der gefundenen Org setzt) und damit unter tenant_isolation.
CREATE POLICY reschedule_task_lookup ON maintenance_task FOR SELECT
    USING (id = NULLIF(current_setting('app.reschedule_task', true), '')::uuid);
