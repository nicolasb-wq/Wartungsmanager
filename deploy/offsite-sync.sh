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

# Zweitprüfung Totalprüfung v4 (Deploy-Audit): VOR dem Spiegeln absichern. Im 'sync'-Modus
# löscht rclone im Ziel alles, was lokal fehlt. Ist das lokale Verzeichnis leer (Volume nicht
# gemountet, Rotations-Bug), spiegelte 'sync' diese Leere und LÖSCHTE damit die letzte Off-Site-
# Kopie — und der Gegenzähler unten trifft nur bei lokal>0, hätte es also NICHT bemerkt. Ein
# leeres Quellverzeichnis darf im sync-Modus nie einen Löschlauf auslösen.
if [ "$MODE" = "sync" ] && [ -z "$DRYRUN" ]; then
  vorab="$(find "$BACKUP_DIR" -maxdepth 1 -type f \
            \( -name 'wartungsmanager-*.sql.gz' -o -name 'wartungsmanager-*.sql.gz.age' \) | wc -l)"
  if [ "$vorab" -eq 0 ]; then
    echo "❌ ABBRUCH: lokal liegen KEINE Dumps — im sync-Modus würde rclone sonst ALLE"
    echo "   Off-Site-Kopien löschen. Mount/Rotation prüfen, oder OFFSITE_MODE=copy setzen."
    exit 1
  fi
fi

echo ">> rclone $MODE $BACKUP_DIR -> $REMOTE (wartungsmanager-*.sql.gz und *.sql.gz.age)"
# Zweitprüfung Etappe 1 (Z-10): Der Filter kannte NUR 'wartungsmanager-*.sql.gz'. Mit gesetztem
# age-Empfänger — der in .env.example ausdrücklich EMPFOHLENEN Konfiguration — heißen die Dumps
# aber '*.sql.gz.age' und matchten nicht. Mit dem Default OFFSITE_MODE=sync hat rclone zusätzlich
# früher gespiegelte Dumps im Bucket als „überzählig" GELÖSCHT. Das WAL-Set wurde ungefiltert
# korrekt gespiegelt, was den Eindruck „läuft" verstärkte — und die Ausgabe war „✅ Off-Site-Spiegel
# aktuell", Exit 0. Ergebnis: die empfohlene, verschlüsselte Konfiguration hatte KEINE Off-Site-Kopie
# der Datenbank, ohne dass irgendetwas darauf hinwies.
# --checksum: die gzip-Dumps sind unveränderlich, Vergleich per Prüfsumme ist
# robust gegen Zeitstempel-Drift zwischen Volume und Bucket.
# shellcheck disable=SC2086
rclone "$MODE" "$BACKUP_DIR" "$REMOTE" \
  --include 'wartungsmanager-*.sql.gz' \
  --include 'wartungsmanager-*.sql.gz.age' \
  --transfers 4 --checksum -v $DRYRUN $CONFIG

# Z-10, zweite Hälfte: nach dem Spiegeln GEGENZÄHLEN. Ein Filter, der nichts trifft, ist von einem
# erfolgreichen Lauf sonst nicht zu unterscheiden — genau daran ist der Fehler oben jahrelang
# unbemerkt geblieben. Liegen lokal Dumps, im Ziel aber keine, ist der Lauf ROT.
if [ -z "$DRYRUN" ]; then
  lokal="$(find "$BACKUP_DIR" -maxdepth 1 -type f \
            \( -name 'wartungsmanager-*.sql.gz' -o -name 'wartungsmanager-*.sql.gz.age' \) | wc -l)"
  # shellcheck disable=SC2086
  fern="$(rclone lsf "$REMOTE" $CONFIG 2>/dev/null | grep -c '^wartungsmanager-.*\.sql\.gz\(\.age\)\?$' || true)"
  echo ">> Abgleich: $lokal Dump(s) lokal, $fern im Ziel."
  if [ "$lokal" -gt 0 ] && [ "$fern" -eq 0 ]; then
    echo "❌ Off-Site-Spiegel leer, obwohl lokal $lokal Dump(s) liegen — Filter oder Ziel prüfen."
    exit 1
  fi
fi

# PITR-Set (Basis-Backups + archivierte WAL) mitspiegeln, falls vorhanden. Ziel
# ist ein EIGENER Unterpfad ($REMOTE/pitr), damit der 'sync'-Modus des Dump-
# Spiegels oben (anderer Pfad) diese Dateien nicht als „überzählig" löscht.
if [ -n "${WAL_ARCHIVE:-}" ] && [ -d "${WAL_ARCHIVE:-/nonexistent}" ]; then
  # Gleiche Absicherung wie oben: ein leeres WAL-Archiv darf im sync-Modus nicht das
  # entfernte pitr/-Set löschen.
  if [ "$MODE" = "sync" ] && [ -z "$DRYRUN" ] \
     && [ -z "$(find "$WAL_ARCHIVE" -mindepth 1 -maxdepth 1 -print -quit)" ]; then
    echo "⚠️  WAL-Archiv leer — PITR-Spiegel übersprungen (sync würde sonst das entfernte pitr/ leeren)."
  else
    echo ">> rclone $MODE $WAL_ARCHIVE -> $REMOTE/pitr (WAL + Basis-Backups)"
    # shellcheck disable=SC2086
    rclone "$MODE" "$WAL_ARCHIVE" "$REMOTE/pitr" \
      --transfers 4 --checksum -v $DRYRUN $CONFIG
    echo "✅ Off-Site-Spiegel PITR aktuell: $WAL_ARCHIVE -> $REMOTE/pitr ($MODE)"
  fi
fi

# Erfolgsmarke schreiben (falls ein beschreibbares Zustandsverzeichnis konfiguriert ist) —
# damit ein dauerhaft scheiternder Off-Site-Lauf per Healthcheck rot wird, statt „Up" zu zeigen
# (gleiche Absicherung wie beim Backup-Dienst, Z-11). Ohne OFFSITE_STATE_DIR bleibt es ein No-op.
if [ -n "${OFFSITE_STATE_DIR:-}" ] && [ -d "$OFFSITE_STATE_DIR" ] && [ -w "$OFFSITE_STATE_DIR" ]; then
  date +%s > "$OFFSITE_STATE_DIR/.last-success"
fi

echo "✅ Off-Site-Spiegel aktuell: $BACKUP_DIR -> $REMOTE ($MODE)"
