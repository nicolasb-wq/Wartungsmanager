#!/bin/sh
# D3 — Off-Site-Spiegel der Backups per rclone. Ein Server-Ausfall (Hetzner) darf
# nicht Daten UND Backup gleichzeitig treffen — deshalb die .sql.gz-Dumps
# zusätzlich auf ein entferntes Ziel (S3, Backblaze B2, …) spiegeln.
#
#   offsite-sync.sh              — einmal spiegeln
#   DRY_RUN=1 offsite-sync.sh    — nur zeigen, was passieren würde
#
# Umgebung:
#   RCLONE_REMOTE   Ziel, z. B. "s3:mein-bucket/wm-backups"  (Pflicht)
#   BACKUP_DIR      Quelle (Default /backups)
#   OFFSITE_MODE    sync = spiegeln (Off-Site-Fenster = lokales Rotationsfenster)
#                   copy = nur hinzufügen, nie löschen (Retention dann per Bucket)
#   RCLONE_CONFIG   Pfad zur rclone.conf (falls nicht am Default-Ort)
#
# POSIX sh (kein bash) — läuft so auch im minimalen rclone/rclone-Container.
set -eu

BACKUP_DIR="${BACKUP_DIR:-/backups}"
REMOTE="${RCLONE_REMOTE:-}"
MODE="${OFFSITE_MODE:-sync}"

command -v rclone >/dev/null 2>&1 || {
  echo "❌ rclone nicht gefunden — auf dem Host installieren (rclone.org) oder den rclone/rclone-Container (Profil 'offsite') nutzen."
  exit 1
}
[ -n "$REMOTE" ] || { echo "❌ RCLONE_REMOTE nicht gesetzt (z. B. s3:mein-bucket/wm-backups)."; exit 1; }
[ -d "$BACKUP_DIR" ] || { echo "❌ BACKUP_DIR fehlt: $BACKUP_DIR"; exit 1; }
case "$MODE" in
  sync|copy) ;;
  *) echo "❌ OFFSITE_MODE muss 'sync' oder 'copy' sein (ist: $MODE)."; exit 1 ;;
esac

DRYRUN=""
[ "${DRY_RUN:-0}" = "1" ] && DRYRUN="--dry-run"
CONFIG=""
[ -n "${RCLONE_CONFIG:-}" ] && CONFIG="--config ${RCLONE_CONFIG}"

echo ">> rclone $MODE $BACKUP_DIR -> $REMOTE (nur wartungsmanager-*.sql.gz)"
# --checksum: die gzip-Dumps sind unveränderlich, Vergleich per Prüfsumme ist
# robust gegen Zeitstempel-Drift zwischen Volume und Bucket.
# shellcheck disable=SC2086
rclone "$MODE" "$BACKUP_DIR" "$REMOTE" \
  --include 'wartungsmanager-*.sql.gz' \
  --transfers 4 --checksum -v $DRYRUN $CONFIG

# PITR-Set (Basis-Backups + archivierte WAL) mitspiegeln, falls vorhanden. Ziel
# ist ein EIGENER Unterpfad ($REMOTE/pitr), damit der 'sync'-Modus des Dump-
# Spiegels oben (anderer Pfad) diese Dateien nicht als „überzählig" löscht.
if [ -n "${WAL_ARCHIVE:-}" ] && [ -d "${WAL_ARCHIVE:-/nonexistent}" ]; then
  echo ">> rclone $MODE $WAL_ARCHIVE -> $REMOTE/pitr (WAL + Basis-Backups)"
  # shellcheck disable=SC2086
  rclone "$MODE" "$WAL_ARCHIVE" "$REMOTE/pitr" \
    --transfers 4 --checksum -v $DRYRUN $CONFIG
  echo "✅ Off-Site-Spiegel PITR aktuell: $WAL_ARCHIVE -> $REMOTE/pitr ($MODE)"
fi

echo "✅ Off-Site-Spiegel aktuell: $BACKUP_DIR -> $REMOTE ($MODE)"
