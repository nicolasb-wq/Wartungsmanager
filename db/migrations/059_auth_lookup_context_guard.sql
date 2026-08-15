-- 059 — Härtung: Pre-Auth-Lookup-Policies an den Auth-Kontext (Dummy-Org) binden.
--
-- BEFUND (Defense-in-Depth): Die Lookup-Policies login_email_lookup (011), feed_user_lookup (010),
-- refresh_token_lookup (011) und reschedule_task_lookup (029) sind PERMISSIVE Policies und werden
-- mit tenant_isolation ODER-verknüpft. Sie hatten KEINE Bindung an den Kontext, in dem sie gedacht
-- sind. Damit konnte JEDE wm_app-Sitzung — auch eine bereits in einem ECHTEN Mandanten
-- authentifizierte — durch Setzen des jeweiligen Lookup-GUCs org-übergreifend lesen:
--   * app_user (login_email_lookup / feed_user_lookup) enthält u. a. password_hash,
--   * refresh_token und maintenance_task analog.
-- Das widerspricht dem Prinzip „die DB erzwingt die Isolation physisch": die Isolation von
-- app_user degradierte faktisch zu „vertraue der App".
--
-- FIX: Alle legitimen Lookups laufen AUSSCHLIESSLICH im Auth-Kontext, in dem app.current_org fest
-- auf die Null-UUID gesetzt ist, BEVOR der Lookup-GUC gesetzt wird
-- (AuthService.SetLookupGucAsync, IcsFeedEfAdapter, CustomerRescheduleEfAdapter). Wir binden jede
-- Policy genau daran. In einem echten Mandanten-Kontext (current_org = echte Org) sind die Policies
-- damit INERT; sichtbar bleibt app_user/refresh_token/maintenance_task dort nur über
-- tenant_isolation (eigene Org). Der Auth-Fluss selbst ist unverändert (er setzt die Null-UUID).
--
-- Die USING-Ausdrücke bleiben sonst identisch (nur die Kontext-Bedingung kommt hinzu). Kein
-- Backend-Change nötig; ALTER POLICY ändert die Sichtbarkeit an Ort und Stelle.

ALTER POLICY login_email_lookup ON app_user
    USING (current_setting('app.current_org', true) = '00000000-0000-0000-0000-000000000000'
           AND email = NULLIF(current_setting('app.login_email', true), '')::citext);

ALTER POLICY feed_user_lookup ON app_user
    USING (current_setting('app.current_org', true) = '00000000-0000-0000-0000-000000000000'
           AND id = NULLIF(current_setting('app.feed_user', true), '')::uuid);

ALTER POLICY refresh_token_lookup ON refresh_token
    USING (current_setting('app.current_org', true) = '00000000-0000-0000-0000-000000000000'
           AND token_hash = NULLIF(current_setting('app.refresh_lookup', true), ''));

ALTER POLICY reschedule_task_lookup ON maintenance_task
    USING (current_setting('app.current_org', true) = '00000000-0000-0000-0000-000000000000'
           AND id = NULLIF(current_setting('app.reschedule_task', true), '')::uuid);
