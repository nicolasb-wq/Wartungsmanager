-- 061 — Härtung: DB-seitige Begrenzung der Portal-Rolle „Kunde" auf ihren eigenen Datensatz.
--
-- BEFUND (Defense-in-Depth): Ein 'kunde'-Login (Migration 057/058) verbindet als wm_app mit
-- app.current_org = seiner Org. tenant_isolation gibt ihm damit LESEND die GANZE Org frei; die
-- Begrenzung auf den eigenen Kunden erzwang bisher AUSSCHLIESSLICH der schmale Portal-Pfad in der
-- App (/api/v1/portal/*, jede Query filtert auf die customer_id aus dem JWT). Für die eine Rolle,
-- die eine externe, semi-vertrauenswürdige Partei ist, widerspricht das dem Prinzip „die DB
-- erzwingt die Isolation physisch": ein vergessener Filter in einem künftigen Portal-Endpunkt
-- gäbe dem Kunden die Daten aller anderen Kunden der Org.
--
-- FIX: Ein zweites, transaktionslokales GUC app.current_customer wird NUR für Portal-Sitzungen
-- gesetzt (TenantClaimMiddleware liest den "cust"-Claim, der TenantTransactionInterceptor setzt
-- das GUC). Restriktive Policies (AS RESTRICTIVE, AND-verknüpft mit tenant_isolation) begrenzen die
-- LESESICHT auf den eigenen Kunden — aber NUR, wenn das GUC gesetzt ist. Bei Büro/Admin/Jobs und
-- allen Roh-SQL-Auth-Pfaden ist es UNGESETZT (NULL) bzw. leer ⇒ die Policy erlaubt alles, es bleibt
-- allein tenant_isolation. Nur FOR SELECT (Portal ist rein lesend; Schreibpfade bleiben unberührt).
--
-- Die Tabellen, die ein Kunde über das Portal liest, sind customer (eigener Datensatz) und invoice
-- (eigene Belege) — genau diese werden begrenzt.

-- WICHTIG: NULLIF(..., '') vor dem ::uuid-Cast — sonst wirft ein leeres GUC „invalid input
-- syntax for type uuid: ''", weil PostgreSQL das OR nicht garantiert kurzschließt und den Cast
-- auch dann auswertet, wenn eine frühere OR-Bedingung true ist. NULLIF macht aus '' (und aus dem
-- ungesetzten NULL) sauber NULL: dann greift die IS-NULL-Bedingung und der Cast bekommt NULL
-- (NULL::uuid = NULL, kein Fehler). Gleiches Muster wie die Lookup-Policies (011/059).
CREATE POLICY portal_customer_scope ON customer AS RESTRICTIVE FOR SELECT
    USING (
        NULLIF(current_setting('app.current_customer', true), '') IS NULL
        OR id = NULLIF(current_setting('app.current_customer', true), '')::uuid
    );

CREATE POLICY portal_invoice_scope ON invoice AS RESTRICTIVE FOR SELECT
    USING (
        NULLIF(current_setting('app.current_customer', true), '') IS NULL
        OR customer_id = NULLIF(current_setting('app.current_customer', true), '')::uuid
    );
