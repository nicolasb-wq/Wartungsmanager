#!/usr/bin/env bash
# D3 — pg_dump-Backups mit Rotation. Zwei Modi:
#   backup.sh once   — ein einzelnes Dump (für Cron/manuell)
#   backup.sh loop   — täglich um ~03:30 dumpen (Dauerlauf im Compose-Service)
#
# Erwartete Umgebung: PGHOST PGUSER PGPASSWORD PGDATABASE, BACKUP_KEEP_DAYS.
# Ziel: /backups (im Compose ein persistentes Volume). Für Off-Site-Backup das
# Volume zusätzlich per rclone/S3 spiegeln (Kommentar am Ende).
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/backups}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
mkdir -p "$BACKUP_DIR"

dump_once() {
  local ts file tmp
  ts="$(date +%Y%m%d-%H%M%S)"
  file="$BACKUP_DIR/wartungsmanager-$ts.sql.gz"
  tmp="$file.partial"
  echo ">> pg_dump -> $file"
  # -Fc wäre kompakter, aber .sql.gz ist ohne Tools inspizierbar/wiederherstellbar.
  # ATOMAR: erst in *.partial schreiben, nur bei Erfolg auf den finalen Namen
  # umbenennen. Sonst hinterlässt ein fehlgeschlagenes pg_dump (DB weg, Platte
  # voll, …) eine abgeschnittene .sql.gz, die restore.sh/offsite später für ein
  # gültiges Backup halten würden. pipefail lässt den if-Zweig sauber greifen.
  if pg_dump --no-owner --clean --if-exists "$PGDATABASE" | gzip -9 > "$tmp"; then
    mv "$tmp" "$file"
    echo ">> fertig ($(du -h "$file" | cut -f1))"
  else
    rm -f "$tmp"
    echo "!! pg_dump fehlgeschlagen — KEIN Backup geschrieben ($file)." >&2
    return 1
  fi
  # Rotation: alles älter als KEEP_DAYS löschen (nur fertige Dumps, nie *.partial).
  find "$BACKUP_DIR" -name 'wartungsmanager-*.sql.gz' -type f -mtime "+$KEEP_DAYS" -print -delete
}

case "${1:-once}" in
  once) dump_once ;;
  loop)
    echo ">> Backup-Dienst gestartet (täglich, Aufbewahrung ${KEEP_DAYS} Tage)."
    while true; do
      # Bis zum nächsten 03:30 schlafen, dann dumpen.
      now=$(date +%s)
      next=$(date -d 'tomorrow 03:30' +%s 2>/dev/null || echo $((now + 86400)))
      sleep $(( next - now ))
      dump_once || echo "!! Backup fehlgeschlagen — nächster Versuch morgen."
    done
    ;;
  *) echo "Aufruf: backup.sh [once|loop]"; exit 2 ;;
esac

# Zurückspielen: siehe deploy/restore.sh (Gegenstück). Rollen müssen vorher
# existieren (migrate-Dienst) — pg_dump sichert GRANTs/RLS, nicht die Rollen.
#
# Off-Site (empfohlen, außerhalb dieses Skripts): das /backups-Volume regelmäßig
# auf Object Storage spiegeln, z. B.  rclone sync /backups remote:wm-backups
# — ein Hetzner-Ausfall darf nicht Daten UND Backup gleichzeitig treffen.
