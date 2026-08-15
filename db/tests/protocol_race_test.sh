#!/usr/bin/env bash
# Race-Condition-Test (Review-Befund F3, gefixt in Migration 009):
# Paralleler Autosave WÄHREND complete muss (a) blockieren und (b) nach dem
# Commit von complete mit 'eingefroren' scheitern; der Messwert bleibt unverändert.
# Harte Assertions: Exit-Code via ON_ERROR_STOP, Mindest-Blockierdauer, Endwert.
set -euo pipefail
DB=wartungsmanager
HOST="${PGHOST:-localhost}"
run_app() { PGPASSWORD=app_dev_pw psql -h "$HOST" -U wm_app -d "$DB" -q "$@"; }

run_app -v ON_ERROR_STOP=1 << 'SQL'
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
-- EIGENE Aufgabe für diesen Test (Migration 064: je Aufgabe genau EIN Protokoll).
-- Vorher hing dieses Protokoll aus Bequemlichkeit an derselben Aufgabe wie der
-- Freeze-Test — reines Test-Gerüst, denn geprüft wird hier allein das Wettrennen
-- zwischen Autosave und Abschluss; die Aufgabe ist dafür beliebig. Eigenes Fenster,
-- damit auch ux_task_plan_duefrom_open (je Plan ein offener Monat) erfüllt bleibt.
INSERT INTO maintenance_task (id, organization_id, plan_id, due_from, due_until) VALUES
 ('aaaaaaaa-0000-0000-0000-0000000000c4','11111111-1111-1111-1111-111111111111',
  'aaaaaaaa-0000-0000-0000-0000000000b1','2026-09-01','2026-09-30');
INSERT INTO protocol (id, organization_id, task_id) VALUES
 ('aaaaaaaa-0000-0000-0000-0000000000e4','11111111-1111-1111-1111-111111111111',
  'aaaaaaaa-0000-0000-0000-0000000000c4');
INSERT INTO protocol_item (organization_id, protocol_id, position, label, item_type, result, measured_value, unit)
VALUES ('11111111-1111-1111-1111-111111111111','aaaaaaaa-0000-0000-0000-0000000000e4',
        10,'Anlagendruck','measurement','ok',1.9,'bar');
COMMIT;
SQL

run_app << 'SQL' &
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
UPDATE protocol SET status='completed', completed_at=now(), content_hash='hash_ueber_1.9'
 WHERE id='aaaaaaaa-0000-0000-0000-0000000000e4';
SELECT pg_sleep(2);
COMMIT;
SQL
A_PID=$!
sleep 0.5

START_MS=$(date +%s%3N)
set +e
run_app -v ON_ERROR_STOP=1 2>/tmp/race_b_err.log << 'SQL'
BEGIN;
SELECT set_config('app.current_org', '11111111-1111-1111-1111-111111111111', true);
UPDATE protocol_item SET measured_value = 777
 WHERE protocol_id='aaaaaaaa-0000-0000-0000-0000000000e4' AND position=10;
COMMIT;
SQL
B_EXIT=$?
set -e
DUR_MS=$(( $(date +%s%3N) - START_MS ))
wait "$A_PID"

[ "$B_EXIT" -ne 0 ] || { echo "FAIL R1: Autosave kam trotz laufendem complete durch (Exit 0)"; exit 1; }
grep -q "eingefroren" /tmp/race_b_err.log \
  || { echo "FAIL R2: erwartete Freeze-Fehlermeldung fehlt"; cat /tmp/race_b_err.log; exit 1; }
[ "$DUR_MS" -ge 1000 ] \
  || { echo "FAIL R3: B hat nicht blockiert (${DUR_MS} ms) — FOR SHARE wirkungslos?"; exit 1; }
WERT=$(run_app -tA -c "SELECT set_config('app.current_org','11111111-1111-1111-1111-111111111111',true);
  SELECT measured_value FROM protocol_item
  WHERE protocol_id='aaaaaaaa-0000-0000-0000-0000000000e4'" | tail -1)
[ "$WERT" = "1.9" ] || { echo "FAIL R4: Messwert wurde verändert: $WERT"; exit 1; }

echo "PASS R1–R4: Autosave blockierte ${DUR_MS} ms, scheiterte korrekt, Messwert unverändert (1.9)"
echo '=== PROTOKOLL-RACE-TEST: ALLE TESTS BESTANDEN ==='
