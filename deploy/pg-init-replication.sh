#!/usr/bin/env bash
# Läuft EINMALIG beim ersten initdb des postgres-Dienstes (docker-entrypoint-
# initdb.d). Trägt eine Replikations-Regel in pg_hba.conf ein, damit der backup-
# Dienst per pg_basebackup ein PITR-Basis-Backup ziehen kann. Ohne diese Zeile
# lässt PostgreSQL Replikationsverbindungen nur von localhost zu — der backup-
# Container hat aber eine eigene interne Compose-IP.
#
# Sicherheit: Die DB hat KEINEN Host-Port (nur das interne Compose-Netz erreicht
# sie), und die Verbindung bleibt passwortgeschützt (scram-sha-256, Superuser-
# Passwort aus dem Secret). Wird PITR NACHTRÄGLICH an einer bestehenden DB
# aktiviert (Volume schon initialisiert), diese Zeile EINMAL manuell in
# $PGDATA/pg_hba.conf ergänzen und 'SELECT pg_reload_conf();' ausführen.
set -euo pipefail

cat >> "$PGDATA/pg_hba.conf" <<'HBA'
# PITR — Basis-Backups (pg_basebackup) aus dem internen Compose-Netz, per Passwort.
host    replication     postgres        all                     scram-sha-256
HBA

echo "pg-init-replication: Replikations-Regel für pg_basebackup ergänzt."
