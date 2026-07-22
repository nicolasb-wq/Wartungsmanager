#!/usr/bin/env bash
# Disaster-Recovery-Drill — beweist, dass backup.sh + restore.sh WIRKLICH
# funktionieren: nicht nur „ein Dump entsteht", sondern der volle Round-Trip
#   migrate → seed (2 Mandanten) → backup → DATENBANK ZERSTÖREN → recover → prüfen
# inklusive der sicherheitskritischen Frage: überlebt die MANDANTENTRENNUNG (RLS)
# den Restore? Ein Backup, dessen Restore die Tenant-Isolation bricht, wäre ein
# Datenleck, kein Backup.
#
# ⚠️ ZERSTÖRT die Datenbank '$PGDATABASE' (Default wartungsmanager) und baut sie
# aus dem Dump neu auf. NUR gegen eine Wegwerf-/Test-DB laufen lassen.
#
# Umgebung: PGHOST PGPORT PGUSER PGPASSWORD (Superuser). Optional PGDATABASE
# (Default wartungsmanager), WM_APP_PASSWORD (Default aus Migration 002: app_dev_pw).
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
export PGDATABASE="${PGDATABASE:-wartungsmanager}"
export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5432}"
export PGUSER="${PGUSER:-postgres}" PGPASSWORD="${PGPASSWORD:-postgres}"
APP_PW="${WM_APP_PASSWORD:-app_dev_pw}"
DRILL_DIR="$(mktemp -d)"; export BACKUP_DIR="$DRILL_DIR"
trap 'rm -rf "$DRILL_DIR"' EXIT

ORG_A='11111111-1111-1111-1111-111111111111'
ORG_B='22222222-2222-2222-2222-222222222222'
su_psql() { psql -v ON_ERROR_STOP=1 -qtA -d postgres "$@"; }         # zur maintenance-DB
in_db()   { psql -v ON_ERROR_STOP=1 -qtA -d "$PGDATABASE" "$@"; }    # zur Ziel-DB (Superuser)
# Als App-Rolle (RLS GILT — wm_app ist NICHT Owner) mit gesetztem Mandanten-GUC:
as_app() { PGPASSWORD="$APP_PW" psql -v ON_ERROR_STOP=1 -qtA -U wm_app -d "$PGDATABASE" "$@"; }

fail=0
step() { echo ""; echo "== $* =="; }
check() { if [ "$2" = "$3" ]; then echo "  ✓ $1 ($2)"; else echo "  ✗ $1 — erwartet '$3', war '$2'"; fail=1; fi; }

step "1) Frische DB + Migrationen (Rollen, Schema, RLS-Policies)"
su_psql -c "DROP DATABASE IF EXISTS $PGDATABASE WITH (FORCE)"
su_psql -c "CREATE DATABASE $PGDATABASE"
bash "$SCRIPT_DIR/migrate.sh" >/dev/null
echo "  ✓ migriert"

step "2) Zwei Mandanten seeden (je 1 Kunde) — Referenzdaten"
in_db -c "
  INSERT INTO organization (id, name, email) VALUES
    ('$ORG_A','DRILL-Betrieb-A','a@drill.test'),
    ('$ORG_B','DRILL-Betrieb-B','b@drill.test');
  INSERT INTO customer (organization_id, display_name) VALUES
    ('$ORG_A','Kunde-A'), ('$ORG_B','Kunde-B');"
check "Kunden vor Backup" "$(in_db -c 'SELECT count(*) FROM customer')" "2"

step "3) Backup ziehen (backup.sh once)"
bash "$SCRIPT_DIR/backup.sh" once >/dev/null
DUMP="$(ls -1t "$BACKUP_DIR"/wartungsmanager-*.sql.gz | head -1)"
echo "  ✓ Dump: $(basename "$DUMP") ($(du -h "$DUMP" | cut -f1))"

step "4) DISASTER — Datenbank komplett droppen"
su_psql -c "DROP DATABASE $PGDATABASE WITH (FORCE)"
check "DB existiert noch?" "$(su_psql -c "SELECT count(*) FROM pg_database WHERE datname='$PGDATABASE'")" "0"

step "5) Recovery per Runbook: leere DB → migrate (Rollen/CONNECT) → restore"
su_psql -c "CREATE DATABASE $PGDATABASE"
bash "$SCRIPT_DIR/migrate.sh" >/dev/null            # Rollen global vorhanden, CONNECT-Grant neu
FORCE=1 bash "$SCRIPT_DIR/restore.sh" "$DUMP" >/dev/null
echo "  ✓ restauriert"

step "6) Datenintegrität (Superuser sieht alles wieder)"
check "Organisationen" "$(in_db -c 'SELECT count(*) FROM organization')" "2"
check "Kunden"         "$(in_db -c 'SELECT count(*) FROM customer')" "2"
check "Kunde-A da"     "$(in_db -c "SELECT display_name FROM customer WHERE organization_id='$ORG_A'")" "Kunde-A"

step "7) SICHERHEIT: Mandantentrennung (RLS) überlebt den Restore"
# wm_app mit Mandant A gesetzt darf GENAU A sehen — niemals B.
# SET LOCAL erzeugt keine Ergebniszeile — so bleibt nur die Kundenliste im Output.
A_SEEN="$(as_app -c "BEGIN; SET LOCAL app.current_org='$ORG_A'; SELECT string_agg(display_name,',' ORDER BY display_name) FROM customer; COMMIT;" | tr -d '[:space:]')"
B_SEEN="$(as_app -c "BEGIN; SET LOCAL app.current_org='$ORG_B'; SELECT string_agg(display_name,',' ORDER BY display_name) FROM customer; COMMIT;" | tr -d '[:space:]')"
check "wm_app@A sieht NUR A" "$A_SEEN" "Kunde-A"
check "wm_app@B sieht NUR B" "$B_SEEN" "Kunde-B"

echo ""
if [ "$fail" = "0" ]; then
  echo "✅ DR-DRILL BESTANDEN — Restore stellt Daten UND Mandantentrennung wieder her."
else
  echo "❌ DR-DRILL FEHLGESCHLAGEN — siehe ✗ oben."
fi
exit "$fail"
