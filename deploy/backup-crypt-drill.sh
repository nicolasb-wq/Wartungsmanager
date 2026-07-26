#!/usr/bin/env bash
# Verschlüsselung-at-rest-Drill — beweist, dass die age-Verschlüsselung der Backups
# WIRKLICH schützt UND wiederherstellbar bleibt. Nicht „eine .age-Datei entsteht",
# sondern der volle Fall:
#   age-Schlüssel → seed (2 Mandanten) → backup.sh (verschlüsselt) →
#   VERTRAULICHKEIT prüfen (Ciphertext ist kein gzip, enthält die Klartextdaten NICHT)
#   → DATENBANK ZERSTÖREN → restore.sh (entschlüsselt mit privater Identität) → prüfen
#   inkl. der Frage: überlebt die MANDANTENTRENNUNG (RLS) den verschlüsselten Round-Trip?
#
# ⚠️ ZERSTÖRT die Datenbank '$PGDATABASE' (Default wartungsmanager). NUR gegen eine
# Wegwerf-/Test-DB laufen lassen. Umgebung: PGHOST PGPORT PGUSER PGPASSWORD (Superuser).
# Braucht 'age' auf dem PATH.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
export PGDATABASE="${PGDATABASE:-wartungsmanager}"
export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5432}"
export PGUSER="${PGUSER:-postgres}" PGPASSWORD="${PGPASSWORD:-postgres}"
APP_PW="${WM_APP_PASSWORD:-app_dev_pw}"
DRILL_DIR="$(mktemp -d)"; export BACKUP_DIR="$DRILL_DIR"
trap 'rm -rf "$DRILL_DIR"' EXIT

command -v age >/dev/null 2>&1 || { echo "❌ age nicht gefunden — dieser Drill braucht age."; exit 2; }

ORG_A='11111111-1111-1111-1111-111111111111'
ORG_B='22222222-2222-2222-2222-222222222222'
MARKER='DRILL-Betrieb-A'
su_psql() { psql -v ON_ERROR_STOP=1 -qtA -d postgres "$@"; }
in_db()   { psql -v ON_ERROR_STOP=1 -qtA -d "$PGDATABASE" "$@"; }
as_app()  { PGPASSWORD="$APP_PW" psql -v ON_ERROR_STOP=1 -qtA -U wm_app -d "$PGDATABASE" "$@"; }

fail=0
step() { echo ""; echo "== $* =="; }
check() { if [ "$2" = "$3" ]; then echo "  ✓ $1 ($2)"; else echo "  ✗ $1 — erwartet '$3', war '$2'"; fail=1; fi; }

step "0) Ephemeres age-Schlüsselpaar (Empfänger öffentlich, Identität privat/offline)"
age-keygen -o "$DRILL_DIR/identity.txt" >/dev/null 2>&1
age-keygen -y "$DRILL_DIR/identity.txt" > "$DRILL_DIR/recipients.txt"    # Empfänger aus Identität ableiten
export BACKUP_AGE_RECIPIENTS_FILE="$DRILL_DIR/recipients.txt"
export RESTORE_AGE_IDENTITY="$DRILL_DIR/identity.txt"
echo "  ✓ Empfänger: $(cat "$DRILL_DIR/recipients.txt")"

step "1) Frische DB + Migrationen (Rollen, Schema, RLS-Policies)"
su_psql -c "DROP DATABASE IF EXISTS $PGDATABASE WITH (FORCE)"
su_psql -c "CREATE DATABASE $PGDATABASE"
bash "$SCRIPT_DIR/migrate.sh" >/dev/null
echo "  ✓ migriert"

step "2) Zwei Mandanten seeden (Klartext-Marker '$MARKER')"
in_db -c "
  INSERT INTO organization (id, name, email) VALUES
    ('$ORG_A','$MARKER','a@drill.test'),
    ('$ORG_B','DRILL-Betrieb-B','b@drill.test');
  INSERT INTO customer (organization_id, display_name) VALUES
    ('$ORG_A','Kunde-A'), ('$ORG_B','Kunde-B');"
check "Kunden vor Backup" "$(in_db -c 'SELECT count(*) FROM customer')" "2"

step "3) Verschlüsseltes Backup ziehen (backup.sh once mit age-Empfänger)"
bash "$SCRIPT_DIR/backup.sh" once >/dev/null
DUMP="$(ls -1t "$BACKUP_DIR"/wartungsmanager-*.sql.gz.age 2>/dev/null | head -1)"
check "Backup ist verschlüsselt (.age)" "$([ -n "$DUMP" ] && echo ja || echo nein)" "ja"
check "kein Klartext-Dump zurückgeblieben" "$(ls -1 "$BACKUP_DIR"/wartungsmanager-*.sql.gz 2>/dev/null | grep -vc '\.age$' || true)" "0"

step "4) VERTRAULICHKEIT: Ciphertext ist unlesbar, Klartext taucht NICHT auf"
check "age-Header vorhanden" "$(head -c 21 "$DUMP")" "age-encryption.org/v1"
check "ist KEIN gültiges gzip mehr" "$(gunzip -t "$DUMP" 2>/dev/null && echo gzip || echo nein)" "nein"
check "Marker NICHT im Klartext des Ciphertexts" "$(grep -a -c "$MARKER" "$DUMP" || true)" "0"
# Gegenprobe: mit privater Identität entschlüsselt IST der Marker da (Backup echt & vollständig).
check "entschlüsselt enthält den Marker" \
  "$(age -d -i "$RESTORE_AGE_IDENTITY" "$DUMP" | gunzip -c | grep -c "$MARKER")" "1"

step "4b) FEHLERFALL: scheiternde Verschlüsselung lässt KEINEN Klartext-Dump liegen (Z-09)"
# Der eigentliche Befund war nicht der Erfolgsfall, sondern der Fehlerfall: backup.sh benannte den
# Klartext-Dump ZUERST final und verschlüsselte DANACH. Ging das schief, blieb der vollständige
# Klartext der Kundendatenbank unter einem Namen liegen, den restore.sh 'latest' akzeptiert und der
# Off-Site-Spiegel in den Bucket geschoben hätte. Realistischer Auslöser: die age-Empfängerdatei
# fehlt und Docker legt für den Bind-Mount stillschweigend ein leeres VERZEICHNIS an — genau das
# wird hier nachgestellt (ein Verzeichnis als Empfängerdatei).
KAPUTT_DIR="$(mktemp -d)"
VORHER="$(ls -1 "$BACKUP_DIR" | wc -l)"
set +e
BACKUP_AGE_RECIPIENTS_FILE="$KAPUTT_DIR" bash "$SCRIPT_DIR/backup.sh" once >/dev/null 2>&1
RC=$?
set -e
check "backup.sh meldet den Fehlschlag (Exit ≠ 0)" "$([ "$RC" -ne 0 ] && echo ja || echo nein)" "ja"
check "KEIN Klartext-Dump entstanden" \
  "$(ls -1 "$BACKUP_DIR"/wartungsmanager-*.sql.gz 2>/dev/null | grep -vc '\.age$' || true)" "0"
check "keine halbe Datei zurückgeblieben (*.partial)" \
  "$(ls -1 "$BACKUP_DIR"/*.partial 2>/dev/null | wc -l)" "0"
check "Backup-Verzeichnis unverändert" "$(ls -1 "$BACKUP_DIR" | wc -l)" "$VORHER"
rmdir "$KAPUTT_DIR"

step "5) DISASTER — Datenbank komplett droppen"
su_psql -c "DROP DATABASE $PGDATABASE WITH (FORCE)"
check "DB existiert noch?" "$(su_psql -c "SELECT count(*) FROM pg_database WHERE datname='$PGDATABASE'")" "0"

step "6) Recovery aus dem VERSCHLÜSSELTEN Backup (restore.sh entschlüsselt transparent)"
su_psql -c "CREATE DATABASE $PGDATABASE"
bash "$SCRIPT_DIR/migrate.sh" >/dev/null
FORCE=1 bash "$SCRIPT_DIR/restore.sh" "$DUMP" >/dev/null
echo "  ✓ entschlüsselt + restauriert"

step "7) Datenintegrität + Mandantentrennung (RLS) überlebt"
check "Organisationen" "$(in_db -c 'SELECT count(*) FROM organization')" "2"
check "Kunden"         "$(in_db -c 'SELECT count(*) FROM customer')" "2"
A_SEEN="$(as_app -c "BEGIN; SET LOCAL app.current_org='$ORG_A'; SELECT string_agg(display_name,',' ORDER BY display_name) FROM customer; COMMIT;" | tr -d '[:space:]')"
B_SEEN="$(as_app -c "BEGIN; SET LOCAL app.current_org='$ORG_B'; SELECT string_agg(display_name,',' ORDER BY display_name) FROM customer; COMMIT;" | tr -d '[:space:]')"
check "wm_app@A sieht NUR A" "$A_SEEN" "Kunde-A"
check "wm_app@B sieht NUR B" "$B_SEEN" "Kunde-B"

echo ""
if [ "$fail" = "0" ]; then
  echo "✅ VERSCHLÜSSELUNG-DRILL BESTANDEN — Backup ist at-rest verschlüsselt UND per privater Identität voll wiederherstellbar (inkl. RLS)."
else
  echo "❌ VERSCHLÜSSELUNG-DRILL FEHLGESCHLAGEN — siehe ✗ oben."
fi
exit "$fail"
