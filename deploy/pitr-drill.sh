#!/usr/bin/env bash
# PITR-Drill — beweist Point-in-Time-Recovery WIRKLICH, nicht nur „WAL werden
# kopiert". Baut dafür eine EIGENE, temporäre PostgreSQL-Instanz (initdb, eigener
# Socket/Port, eigenes Archiv) — die echte Datenbank wird NICHT angefasst — und
# fährt den vollen Fall:
#   initdb + archive_mode=on
#   → Zeile 1 (vor Basis-Backup)  → pg_basebackup
#   → Zeile 2 (vor Zielzeit)      → ZIELZEIT = now()
#   → Zeile 3 (nach Zielzeit)     → WAL erzwingen + archivieren
#   → Basis-Backup zurückspielen + restore_command + recovery_target_time = ZIELZEIT
#   → Recovery promotet am Ziel → GENAU Zeile 1+2 da, Zeile 3 (nach Ziel) FEHLT.
# Damit ist bewiesen: aus Basis-Backup + archivierten WAL lässt sich der Stand zu
# einem BELIEBIGEN Zeitpunkt rekonstruieren (RPO → nahe 0 statt „letzter Nacht-Dump").
#
# Läuft eigenständig und aufräumend (mktemp, trap). KANN NICHT als root laufen
# (initdb verweigert das) — als DB-/postgres-Nutzer starten. PG-Tools müssen auf
# dem PATH sein oder per PGBIN=/pfad/zu/pg/bin übergeben werden.
set -euo pipefail

PGBIN="${PGBIN:-}"; [ -n "$PGBIN" ] && PGBIN="${PGBIN%/}/"
INITDB="${PGBIN}initdb"; PGCTL="${PGBIN}pg_ctl"; BASEBACKUP="${PGBIN}pg_basebackup"; PSQL="${PGBIN}psql"

if [ "$(id -u)" = "0" ]; then
  echo "❌ initdb kann nicht als root laufen. Als DB-/postgres-Nutzer starten," >&2
  echo "   z. B.:  su postgres -c 'PGBIN=/usr/lib/postgresql/16/bin bash $0'" >&2
  exit 2
fi

WORK="$(mktemp -d)"
DATA="$WORK/data"; RESTORE="$WORK/restore"; SOCK="$WORK/sock"
ARCHIVE="$WORK/archive"; BASE="$WORK/base"
PORT_SRC=5599; PORT_RST=5600
mkdir -p "$ARCHIVE" "$BASE" "$SOCK"
export PGHOST="$SOCK" PGDATABASE=postgres

cleanup() {
  "$PGCTL" -D "$DATA" stop -m immediate >/dev/null 2>&1 || true
  "$PGCTL" -D "$RESTORE" stop -m immediate >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

src() { "$PSQL" -qtA -p "$PORT_SRC" "$@"; }
rst() { "$PSQL" -qtA -p "$PORT_RST" "$@"; }

fail=0
check() { if [ "$2" = "$3" ]; then echo "  ✓ $1 ($2)"; else echo "  ✗ $1 — erwartet '$3', war '$2'"; fail=1; fi; }

echo "== 1) Temporäre Instanz mit WAL-Archivierung (archive_mode=on) =="
"$INITDB" -D "$DATA" -U postgres --auth=trust >/dev/null
cat >> "$DATA/postgresql.conf" <<EOF
listen_addresses = ''
unix_socket_directories = '$SOCK'
port = $PORT_SRC
wal_level = replica
archive_mode = on
archive_command = 'test ! -f $ARCHIVE/%f && cp %p $ARCHIVE/%f'
EOF
"$PGCTL" -D "$DATA" -w -l "$WORK/pg-src.log" start >/dev/null
echo "  ✓ Quelle läuft (Archiv: $ARCHIVE)"

echo "== 2) Zeile 1 (vor Basis-Backup) + pg_basebackup =="
src -c "CREATE TABLE drill(id int PRIMARY KEY, note text, at timestamptz DEFAULT now())" >/dev/null
src -c "INSERT INTO drill(id,note) VALUES (1,'vor-basis')" >/dev/null
"$BASEBACKUP" -D "$BASE/b1" -Ft -z -Xfetch -p "$PORT_SRC" -U postgres >/dev/null
echo "  ✓ Basis-Backup gezogen"

echo "== 3) Zeile 2 (vor Ziel) → ZIELZEIT merken → Zeile 3 (nach Ziel) =="
src -c "INSERT INTO drill(id,note) VALUES (2,'vor-ziel')" >/dev/null
TARGET="$(src -c "SELECT now()")"
src -c "SELECT pg_sleep(1)" >/dev/null                       # klare zeitliche Trennung
src -c "INSERT INTO drill(id,note) VALUES (3,'nach-ziel')" >/dev/null
echo "  ✓ Zielzeit = $TARGET (Zeile 3 liegt danach)"

echo "== 4) WAL mit Zeile 3 abschließen + archivieren =="
SEG="$(src -c "SELECT pg_walfile_name(pg_current_wal_lsn())")"   # Segment, das Zeile 3 hält
src -c "SELECT pg_switch_wal()" >/dev/null                       # schließt es → Archivierung
for _ in $(seq 1 30); do [ -f "$ARCHIVE/$SEG" ] && break; sleep 0.5; done
[ -f "$ARCHIVE/$SEG" ] || { echo "  ✗ WAL-Segment $SEG wurde nicht archiviert"; exit 1; }
echo "  ✓ Segment $SEG im Archiv ($(ls -1 "$ARCHIVE" | grep -vc '\.')x WAL gesamt)"
"$PGCTL" -D "$DATA" -m fast stop >/dev/null

echo "== 5) Recovery: Basis-Backup + restore_command + recovery_target_time =="
mkdir -p "$RESTORE"; chmod 700 "$RESTORE"
tar xzf "$BASE/b1/base.tar.gz" -C "$RESTORE"
# -Xfetch legt die WAL bereits in base.tar.gz (pg_wal/) ab; -Xstream schriebe ein
# separates pg_wal.tar.gz. Beide Fälle abdecken.
[ -f "$BASE/b1/pg_wal.tar.gz" ] && { mkdir -p "$RESTORE/pg_wal"; tar xzf "$BASE/b1/pg_wal.tar.gz" -C "$RESTORE/pg_wal"; }
cat >> "$RESTORE/postgresql.conf" <<EOF
unix_socket_directories = '$SOCK'
port = $PORT_RST
archive_mode = off
restore_command = 'cp $ARCHIVE/%f %p'
recovery_target_time = '$TARGET'
recovery_target_action = 'promote'
EOF
touch "$RESTORE/recovery.signal"                  # PG geht in Archiv-Recovery
"$PGCTL" -D "$RESTORE" -w -l "$WORK/pg-rst.log" start >/dev/null
echo "  ✓ Recovery abgeschlossen (am Ziel promotet)"

echo "== 6) Prüfung: Stand exakt zur Zielzeit =="
SEEN="$(rst -c "SELECT string_agg(note,',' ORDER BY id) FROM drill")"
check "Zeile 1 (vor-basis) + Zeile 2 (vor-ziel) da" "$SEEN" "vor-basis,vor-ziel"
check "Zeile 3 (nach-ziel) FEHLT nach PITR" "$(rst -c "SELECT count(*) FROM drill WHERE note='nach-ziel'")" "0"

echo ""
if [ "$fail" = "0" ]; then
  echo "✅ PITR-DRILL BESTANDEN — Wiederherstellung auf einen frei gewählten Zeitpunkt funktioniert."
else
  echo "❌ PITR-DRILL FEHLGESCHLAGEN — siehe ✗ oben."
fi
exit "$fail"
