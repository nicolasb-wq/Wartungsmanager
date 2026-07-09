-- 009_freeze_race_fix.sql
-- Review-Befund F3 (Race Condition, live bewiesen): Der Item-Freeze-Trigger las
-- den Protokollstatus OHNE Sperre. Unter READ COMMITTED konnte ein paralleler
-- Autosave den Draft-Status sehen, während complete lief, und NACH dem Einfrieren
-- committen ⇒ content_hash passte nicht mehr zum Inhalt (Revisionsschutz gebrochen).
-- Fix: FOR SHARE — der Trigger wartet auf die complete-Transaktion und sieht
-- danach den committeten Status 'completed' ⇒ RAISE. (complete's UPDATE nimmt
-- die Zeilensperre; FOR SHARE kollidiert damit gewollt.)
CREATE OR REPLACE FUNCTION forbid_item_change_when_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE proto_status text; pid uuid;
BEGIN
    pid := COALESCE(NEW.protocol_id, OLD.protocol_id);
    SELECT status INTO proto_status FROM protocol WHERE id = pid FOR SHARE;
    IF proto_status IS NULL THEN
        RAISE EXCEPTION 'Protokoll % existiert nicht (oder fremde Org).', pid;
    END IF;
    IF proto_status = 'completed' THEN
        RAISE EXCEPTION 'Prüfpunkte des abgeschlossenen Protokolls % sind eingefroren.', pid
            USING ERRCODE = 'raise_exception';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;
