-- 050_audit_insert_restore_system_events.sql
--
-- Prüfbefund P-07 — RÜCKNAHME einer Regression aus Migration 049.
--
-- Was schiefging: 049 hat die Audit-INSERT-Policy auf
--     WITH CHECK (organization_id = current_setting('app.current_org')::uuid)
-- verengt, mit der Begründung, die Policy sei noch WITH CHECK (true). Das war FALSCH:
-- 003 hatte zwar WITH CHECK (true), aber 007_audit_policy_fix.sql hat das bereits
-- korrigiert — und dabei BEWUSST eine Ausnahme stehen lassen:
--
--     WITH CHECK (organization_id IS NULL          -- Systemereignisse ohne Org
--                 OR organization_id = current_setting('app.current_org')::uuid)
--
-- 049 hat diese Ausnahme ersatzlos gestrichen und damit nichts gehärtet, sondern nur eine
-- vorgesehene Fähigkeit entfernt: Systemereignisse ohne Org-Bezug (Kill-Switch betätigt,
-- org-übergreifende Wartungsvorgänge) lassen sich seither nicht mehr protokollieren.
--
-- Warum es niemand gemerkt hat: Der AuditLogger lässt die organization_id ausnahmslos vom
-- SaveChanges-Interceptor setzen; es gibt derzeit KEINEN Schreibpfad mit NULL-Org. Die
-- Regression ist deshalb latent — sie schlägt erst zu, wenn ein solcher Pfad entsteht.
--
-- Diese Migration stellt die 007-Fassung wieder her. Die Mandantengrenze bleibt unverändert
-- scharf: Schreiben mit FREMDER organization_id ist weiterhin ausgeschlossen, Lesen ist
-- ohnehin strikt org-scoped (audit_read, 003). Rein additive Korrektur, kein Schema-/
-- Spaltenwechsel, kein Datenverlust.

ALTER POLICY audit_insert ON audit_log
    WITH CHECK (organization_id IS NULL          -- Systemereignisse ohne Org (wie 007)
                OR organization_id = current_setting('app.current_org')::uuid);
