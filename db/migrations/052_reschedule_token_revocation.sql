-- 052 — Z-5 (aus der Erstprüfung): Widerruf für den login-losen Verschiebe-Link.
--
-- Ausgangslage: Der Verschiebe-Token war ein reines HMAC über die Aufgaben-Id, OHNE
-- Ablauf und OHNE Widerruf. Wer den Link einmal hatte (weitergeleitete Mail, Backup des
-- Postfachs, Blick über die Schulter), konnte die Termindaten dieses Kunden auf
-- unbestimmte Zeit einsehen. Der Ablauf steckt ab jetzt IM Token (Ausstellzeitpunkt,
-- signiert mitgeführt) und braucht kein Schema. Der WIDERRUF braucht einen Merker in
-- der Datenbank — das ist diese Spalte.
--
-- Semantik: Ein Token gilt nur, wenn sein Ausstellzeitpunkt >= reschedule_revoked_before
-- ist. NULL heißt „nie widerrufen". Bewusst EIN Zeitstempel statt einer Sperrliste: der
-- einzige fachlich sinnvolle Widerruf ist „alle Links zu dieser Aufgabe sind tot" (z. B.
-- weil die Mail an die falsche Adresse ging). Eine Liste einzelner Token wäre mehr
-- Verwaltung ohne zusätzlichen Nutzen.
--
-- Alt-Token (Format ohne Ausstellzeitpunkt) können ihr Alter nicht belegen. Sie werden
-- deshalb, sobald für eine Aufgabe ein Widerruf gesetzt ist, IMMER abgelehnt —
-- fail-closed. Das ist die einzige Auslegung, die den Widerruf nicht aushebelt.

ALTER TABLE maintenance_task
    ADD COLUMN IF NOT EXISTS reschedule_revoked_before timestamptz;

COMMENT ON COLUMN maintenance_task.reschedule_revoked_before IS
    'Z-5: Verschiebe-Links, die vor diesem Zeitpunkt ausgestellt wurden, sind ungültig. '
    'NULL = nie widerrufen. Alt-Token ohne Ausstellzeitpunkt gelten bei gesetztem Wert nie.';
