# Disaster-Recovery — Backup & Restore (Wartungsmanager)

Stand: 2026-07-22. Bezug: `deploy/backup.sh`, `deploy/restore.sh`,
`deploy/restore-drill.sh`, `deploy/migrate.sh`. Datenbank: PostgreSQL 16,
Row-Level-Security (Mandantentrennung über `app.current_org`).

> **Bewiesen (nicht behauptet):** `deploy/restore-drill.sh` spielt den kompletten
> Fall automatisch durch — seed 2 Mandanten → Backup → **Datenbank droppen** →
> Recovery → Prüfung — und bestätigt, dass **Daten UND RLS-Mandantentrennung**
> wiederhergestellt werden. Lauf zuletzt grün (7/7 Checks).

## Was gesichert wird
- **`backup.sh once`** zieht ein `pg_dump --no-owner --clean --if-exists` als
  `wartungsmanager-<ts>.sql.gz` nach `$BACKUP_DIR` (Compose: persistentes Volume),
  atomar (erst `*.partial`, dann umbenennen), Rotation nach `BACKUP_KEEP_DAYS` (14).
- **`backup.sh loop`** läuft als Compose-Dienst und dumpt täglich ~03:30.
- Der Dump enthält Schema, Daten, **GRANTs und RLS-Policies** — aber **NICHT die
  Rollen** (`wm_app`/`wm_migrator` sind global) und **nicht den DB-CONNECT-Grant**.
  Deshalb läuft im Recovery `migrate.sh` VOR dem Restore.

⚠️ **Off-Site:** Das `/backups`-Volume zusätzlich auf Object Storage spiegeln
(`deploy/offsite-sync.sh` / rclone). Ein Hetzner-Ausfall darf nicht Daten **und**
Backup gleichzeitig treffen.

## Recovery — Reihenfolge (genau so)
Gilt für „DB verloren/korrupt" bis „ganzer Server neu".

```bash
# Umgebung: PGHOST PGPORT PGUSER(Superuser) PGPASSWORD, plus die Rollen-Secrets.
# 1) PostgreSQL läuft, Ziel-DB existiert (sonst anlegen):
psql -d postgres -c "CREATE DATABASE wartungsmanager"      # nur falls sie fehlt

# 2) Rollen + CONNECT-Grant + Schema-Gerüst herstellen (idempotent):
WM_APP_PASSWORD=… WM_MIGRATOR_PASSWORD=… bash deploy/migrate.sh

# 3) Jüngstes (oder gewähltes) Backup einspielen — --clean baut die Objekte neu:
bash deploy/restore.sh              # oder: restore.sh /pfad/wartungsmanager-<ts>.sql.gz

# 4) App-Neustart für frische Pool-Verbindungen:
docker compose -f deploy/compose.prod.yml restart api

# 5) Falls das Backup ÄLTER als neuere Migrationen ist: erneut migrieren (idempotent):
bash deploy/migrate.sh
```

`restore.sh` fragt vor dem Überschreiben nach (`FORCE=1` überspringt das für
Automation). `ON_ERROR_STOP=1` bricht bei echten Fehlern ab statt halb
wiederherzustellen.

## Nach dem Restore verifizieren
- Login funktioniert, ein Kunde/eine Aufgabe eines bekannten Betriebs ist sichtbar.
- **Wichtig (Sicherheit):** Mandantentrennung greift — ein Nutzer sieht NUR die
  Daten seines Betriebs. Genau das prüft der Drill automatisch (Schritt 7).

## Den Drill selbst fahren (Übung / nach Änderungen an Schema/Backup)
```bash
# ⚠️ ZERSTÖRT die Ziel-DB (Default wartungsmanager) — nur gegen eine Wegwerf-DB!
PGHOST=localhost PGUSER=postgres PGPASSWORD=… bash deploy/restore-drill.sh
# erwartet zum Schluss: "✅ DR-DRILL BESTANDEN"
```
Empfehlung: den Drill regelmäßig (z. B. quartalsweise) und nach jeder Schema-/
Backup-Änderung laufen lassen — ein ungetestetes Backup ist kein Backup.

## Grenzen / offen
- Der Drill nutzt die **Dev-Rollenpasswörter** (Migration 002). Im Betrieb setzt
  `migrate.sh` sie aus Secrets; der Recovery-Ablauf ist identisch.
- **Point-in-Time-Recovery** (WAL-Archiving) ist NICHT eingerichtet — der Restore
  geht auf den Stand des letzten täglichen Dumps. Datenverlustfenster: bis ~24 h.
  Falls das zu viel ist, WAL-Archiving/Basebackup als späteres Inkrement.
