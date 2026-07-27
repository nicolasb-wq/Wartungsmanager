-- 056 — v2-Fund V2-7: Der Foto-Freeze-Trigger hatte die Race-Lücke, die 009 für den
-- Prüfpunkt-Trigger längst geschlossen hat.
--
-- `forbid_photo_change_when_frozen` (031) liest den Protokollstatus OHNE Sperre. Unter
-- READ COMMITTED kann parallel zu einem laufenden `complete` (das die protocol-Zeile
-- sperrt, aber noch nicht committet hat) ein `INSERT INTO protocol_photo` den noch
-- committeten Status 'draft' sehen und durchgehen. Committen dann beide, hängt an einem
-- abgeschlossenen, hash-versiegelten Protokoll nachträglich ein Foto — genau der
-- Revisionsschutz-Bruch, den 009 als „content_hash passt nicht mehr zum Inhalt" beschreibt.
--
-- Fix wie in 009: `FOR SHARE`. Der Trigger wartet damit auf die `complete`-Transaktion und
-- sieht anschließend den committeten Status 'completed' ⇒ RAISE. Der DSGVO-Bypass
-- (anonymizing_bypass) bleibt unverändert, sonst könnte die Anonymisierung eingefrorene
-- Fotos nicht mehr entfernen.

CREATE OR REPLACE FUNCTION forbid_photo_change_when_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE proto_status text;
BEGIN
    SELECT status INTO proto_status
      FROM protocol
     WHERE id = COALESCE(NEW.protocol_id, OLD.protocol_id)
       FOR SHARE;
    IF proto_status = 'completed' AND NOT anonymizing_bypass() THEN
        RAISE EXCEPTION 'Fotos des abgeschlossenen Protokolls sind eingefroren.'
            USING ERRCODE = 'raise_exception';
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$;
