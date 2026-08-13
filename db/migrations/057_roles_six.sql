-- 057 — Rollen von 3 auf 6 erweitern (Konzept: Geschäftsführer, Disponent, Büro,
-- Monteur, Kunde, Administrator).
--
-- WARUM: Das Produktkonzept unterscheidet sechs Rollen. Bisher kennt das Datenmodell
-- nur admin/office/technician. Die CHECK-Bedingung aus 001_core_schema.sql lässt genau
-- diese drei Strings zu — neue Rollen würden am Constraint abprallen.
--
-- WARUM ADDITIV (keine Datenmigration): Die drei bestehenden Strings bleiben unverändert
-- gültig (administrator/buero/monteur sind nur ANZEIGE-Namen für admin/office/technician).
-- Bestehende Zeilen, JWT-Claims und Refresh-Sitzungen bleiben deshalb unangetastet. Neu
-- hinzu kommen 'geschaeftsfuehrer', 'disponent' und 'kunde'. 'kunde' ist bewusst schon
-- erlaubt, bekommt aber serverseitig noch keine Rechte (Etappe B: eigene RLS-Begrenzung).
--
-- RÜCKBAU: Die alte Bedingung wieder herstellen (nur möglich, solange keine Zeile eine
-- der neuen Rollen trägt).

ALTER TABLE app_user DROP CONSTRAINT IF EXISTS app_user_role_check;

ALTER TABLE app_user
    ADD CONSTRAINT app_user_role_check
    CHECK (role IN ('admin','office','technician','geschaeftsfuehrer','disponent','kunde'));
