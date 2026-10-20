#!/usr/bin/env bash
# D3 — Restore eines backup.sh-Dumps (.sql.gz) in die Datenbank. Gegenstück zu
# backup.sh: ein Backup, das man nicht zurückspielen kann, ist kein Backup.
#
#   restore.sh                 — jüngstes Dump aus BACKUP_DIR
#   restore.sh latest          — dito
#   restore.sh /pfad/dump.sql.gz        (oder .sql.gz.age = verschlüsselt)
#
# Erwartete Umgebung: PGHOST PGUSER PGPASSWORD PGDATABASE (wie backup.sh),
# optional BACKUP_DIR (Default /backups). PGUSER muss Superuser sein (die Daten
# umgehen so die RLS beim Laden). FORCE=1 überspringt die Sicherheitsabfrage
# (für Automation/Tests).
#
# Verschlüsselte Backups (.age): RESTORE_AGE_IDENTITY auf die OFFLINE verwahrte
# private age-Identität zeigen lassen — restore.sh entschlüsselt dann transparent.
# Ohne die private Identität ist ein .age-Backup NICHT wiederherstellbar.
#
# WICHTIG: pg_dump sichert GRANTs/RLS-Policies, aber NICHT die Rollen selbst
# (die sind global). Vor dem Restore müssen wm_app/wm_migrator existieren — im
# Compose legt sie der migrate-Dienst an. Reihenfolge bei Disaster-Recovery:
#   1) postgres hochfahren  2) migrate laufen lassen (Rollen + Passwörter)
#   3) restore.sh           4) docker compose restart api_blue api_green
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/backups}"
PGDATABASE="${PGDATABASE:-wartungsmanager}"
FILE="${1:-latest}"

if [ "$FILE" = "latest" ]; then
  # Jüngstes Dump — Klartext ODER verschlüsselt (.age), rein nach Zeitstempel.
  FILE="$({ ls -1t "$BACKUP_DIR"/wartungsmanager-*.sql.gz "$BACKUP_DIR"/wartungsmanager-*.sql.gz.age 2>/dev/null || true; } | head -1)"
  [ -n "$FILE" ] || { echo "❌ Kein Dump in $BACKUP_DIR gefunden."; exit 1; }
fi
[ -f "$FILE" ] || { echo "❌ Datei nicht gefunden: $FILE"; exit 1; }

echo "!! ACHTUNG: Restore ÜBERSCHREIBT die Datenbank '$PGDATABASE' auf ${PGHOST:-localhost}."
echo "   Quelle: $FILE ($(du -h "$FILE" | cut -f1))"
if [ "${FORCE:-0}" != "1" ]; then
  read -r -p "   Wirklich wiederherstellen? (tippe: ja) " ans
  [ "$ans" = "ja" ] || { echo "Abgebrochen."; exit 1; }
fi

echo ">> Restore läuft … (der Dump droppt+erzeugt die Objekte selbst, --clean)"
# ON_ERROR_STOP: bei echtem Fehler abbrechen statt halb wiederherzustellen. Die
# DROP-Anweisungen des Dumps sind IF-EXISTS-gehärtet, laufen also sauber durch.
# Verschlüsselte Quelle (.age) wird per age + privater Identität transparent
# entschlüsselt und direkt in die Pipe gestreamt (kein Klartext auf der Platte).
if [ "${FILE##*.}" = "age" ]; then
  command -v age >/dev/null 2>&1 || { echo "❌ age nicht gefunden — für .age-Backups nötig."; exit 1; }
  [ -n "${RESTORE_AGE_IDENTITY:-}" ] || { echo "❌ Verschlüsseltes Backup, aber RESTORE_AGE_IDENTITY (private age-Identität) nicht gesetzt."; exit 1; }
  [ -f "$RESTORE_AGE_IDENTITY" ] || { echo "❌ RESTORE_AGE_IDENTITY zeigt auf keine Datei: $RESTORE_AGE_IDENTITY"; exit 1; }
  age -d -i "$RESTORE_AGE_IDENTITY" "$FILE" | gunzip -c | psql -v ON_ERROR_STOP=1 -q "$PGDATABASE"
else
  gunzip -c "$FILE" | psql -v ON_ERROR_STOP=1 -q "$PGDATABASE"
fi

echo "✅ Restore fertig."
echo "   Danach: 'docker compose -f deploy/compose.prod.yml restart api_blue api_green' (frische Pool-Verbindungen)"
echo "   und 'bash deploy/migrate.sh' erneut, falls das Backup vor neueren Migrationen liegt (idempotent)."
