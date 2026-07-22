# Disaster-Recovery — Backup & Restore (Wartungsmanager)

Stand: 2026-07-22. Bezug: `deploy/backup.sh`, `deploy/restore.sh`,
`deploy/restore-drill.sh`, `deploy/pitr-drill.sh`, `deploy/backup-crypt-drill.sh`,
`deploy/pg-init-replication.sh`, `deploy/Dockerfile.backup`, `deploy/migrate.sh`.
Datenbank: PostgreSQL 16, Row-Level-Security (Mandantentrennung über `app.current_org`).

> **Bewiesen (nicht behauptet):**
> - `deploy/restore-drill.sh` spielt den logischen Fall automatisch durch — seed 2
>   Mandanten → Backup → **Datenbank droppen** → Recovery → Prüfung — und bestätigt,
>   dass **Daten UND RLS-Mandantentrennung** wiederhergestellt werden (7/7 Checks).
> - `deploy/pitr-drill.sh` beweist **Point-in-Time-Recovery** auf einer eigenen
>   Wegwerf-Instanz: Basis-Backup + archivierte WAL → Recovery **auf eine frei
>   gewählte Zielzeit** → eine NACH der Zielzeit geschriebene Zeile fehlt korrekt,
>   die davor geschriebenen sind da. Lauf zuletzt grün.
> - `deploy/backup-crypt-drill.sh` beweist **Verschlüsselung-at-rest**: Backup mit
>   age-Empfänger → der Ciphertext ist **kein gzip mehr** und enthält die
>   Klartextdaten **nicht** → Drop → `restore.sh` entschlüsselt mit der privaten
>   Identität → Daten UND RLS zurück. Lauf zuletzt grün.

## Zwei Sicherungsebenen
1. **Logisches Dump** (`backup.sh once`, täglich): einfacher, ohne Tools
   inspizierbarer Voll-Restore auf den Stand des letzten Dumps.
2. **PITR** (WAL-Archiving + `backup.sh basebackup`, sonntags): Wiederherstellung
   auf einen **beliebigen Zeitpunkt** — Datenverlustfenster nahe 0 statt bis ~24 h.

Die Ebenen ergänzen sich: das Dump ist der bequeme Normalfall, PITR der Fall
„wir müssen kurz vor den Fehler zurück" (versehentliches Massen-Update o. Ä.).

## Verschlüsselung-at-rest (optional, empfohlen)
Ist eine age-Empfängerdatei konfiguriert (`BACKUP_AGE_RECIPIENTS_FILE`), werden
**Dumps und Basis-Backups** mit [`age`](https://age-encryption.org) im
**Public-Key-Modus** verschlüsselt (`*.sql.gz.age`, `*.tar.gz.age`).

- **Bedrohungsmodell:** Backups, die den Server verlassen (Off-Site-Bucket, Transit)
  oder auf dem Backup-Volume liegen, sind für Dritte **unlesbar**. Auf dem Server
  liegt NUR der **öffentliche** Empfänger — selbst ein kompromittierter Server kann
  vorhandene Backups nicht entschlüsseln (die private Identität ist nicht da).
- **Einrichtung:** `age-keygen -o identity.txt` auf einem sicheren Rechner (NICHT
  am Server), Empfänger via `age-keygen -y identity.txt` nach `deploy/age/
  recipients.txt`, dann `BACKUP_AGE_RECIPIENTS_FILE=/age/recipients.txt` in der `.env`.
- **Restore:** `RESTORE_AGE_IDENTITY` auf die private `identity.txt` zeigen lassen;
  `restore.sh` entschlüsselt `.age`-Dumps transparent (Stream, kein Klartext auf Platte).
- **Grenzen (ehrlich):** Verschlüsselt sind die *Artefakte* (Dumps + Basis-Backups).
  Die **WAL-Segmente** im `wal_archive` liegen lokal im Klartext (sie über
  `archive_command` zu verschlüsseln birgt das Risiko, bei age-Fehlern die
  WAL-Archivierung — und damit Schreibzugriffe — zu blockieren). Für vollständig
  verschlüsselte Off-Site-Kopien inkl. WAL das PITR-Set zusätzlich über einen
  rclone-`crypt`-Remote spiegeln.

> ⚠️ **Schlüsselverlust ist irreversibel:** Geht die private `identity.txt` verloren,
> sind ALLE `.age`-Backups **unwiderruflich unlesbar** — es gibt keine
> Wiederherstellung, kein Zurücksetzen (wie ein verlorener Android-Signing-Key).
> Die Identität offline UND redundant verwahren (z. B. zwei getrennte, verschlüsselte
> Datenträger / ein Passwort-Manager-Tresor).

## Was gesichert wird
- **`backup.sh once`** zieht ein `pg_dump --no-owner --clean --if-exists` als
  `wartungsmanager-<ts>.sql.gz` nach `$BACKUP_DIR` (Compose: persistentes Volume),
  atomar (erst `*.partial`, dann umbenennen), Rotation nach `BACKUP_KEEP_DAYS` (14).
- **`backup.sh loop`** läuft als Compose-Dienst und dumpt täglich ~03:30.
- Der Dump enthält Schema, Daten, **GRANTs und RLS-Policies** — aber **NICHT die
  Rollen** (`wm_app`/`wm_migrator` sind global) und **nicht den DB-CONNECT-Grant**.
  Deshalb läuft im Recovery `migrate.sh` VOR dem Restore.

### PITR: WAL-Archiving + Basis-Backups
- Der `postgres`-Dienst läuft mit `archive_mode=on` und einem `archive_command`,
  das jedes vollgeschriebene WAL-Segment **genau einmal** ins `wal_archive`-Volume
  kopiert (`test ! -f … && cp …` — kein Überschreiben schon archivierter Segmente).
- **`backup.sh basebackup`** zieht ein physisches `pg_basebackup` (`-Ft -z -Xfetch`)
  als PITR-Anker nach `wal_archive/base/base-<ts>` und notiert in `base-<ts>.startwal`
  eine **konservative** Untergrenze der noch benötigten WAL. Im `loop` läuft das
  sonntags automatisch. WAL vor dem ältesten behaltenen Anker räumt
  `pg_archivecleanup` weg (Aufbewahrung `BACKUP_KEEP_DAYS`).
- `pg_basebackup` braucht eine **Replikationsverbindung**; `pg-init-replication.sh`
  trägt dafür beim ersten Init eine `host replication postgres … scram-sha-256`-Zeile
  in `pg_hba.conf` ein (nur internes Compose-Netz, passwortgeschützt). Bei
  **Nachrüstung an bestehender DB**: Zeile einmal manuell ergänzen + `pg_reload_conf()`.
- **Beide off-site spiegeln:** `offsite-sync.sh` schiebt die Dumps nach `$REMOTE`
  und das PITR-Set (`wal_archive`) nach `$REMOTE/pitr`.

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

## Recovery auf einen ZEITPUNKT (PITR)
Für „zurück auf kurz vor den Fehler" (z. B. versehentliches Massen-Update). Setzt
ein Basis-Backup **vor** der Zielzeit und lückenlose WAL bis zur Zielzeit voraus.
Bewiesen durch `deploy/pitr-drill.sh` (eigene Wegwerf-Instanz).

```bash
# 0) Zielzeit festlegen (Zeitpunkt, auf den zurückgespielt werden soll):
TARGET='2026-07-22 14:59:00+00'

# 1) postgres-Dienst stoppen, JÜNGSTES Basis-Backup VOR der Zielzeit auswählen:
docker compose -f deploy/compose.prod.yml stop postgres
#    Basis-Backups liegen im wal_archive-Volume unter base/base-<ts>/.

# 2) In ein LEERES Datenverzeichnis auspacken (NICHT das kaputte überschreiben —
#    erst sichern). base.tar.gz enthält bei -Xfetch bereits die Anfahr-WAL:
tar xzf base/base-<ts>/base.tar.gz -C <PGDATA_NEU>

# 3) Recovery konfigurieren: restore_command holt WAL aus dem Archiv, das Ziel
#    ist die Zeit, danach promoten. recovery.signal löst die Archiv-Recovery aus:
cat >> <PGDATA_NEU>/postgresql.conf <<EOF
restore_command = 'cp /wal_archive/%f %p'
recovery_target_time = '$TARGET'
recovery_target_action = 'promote'
EOF
touch <PGDATA_NEU>/recovery.signal

# 4) postgres auf <PGDATA_NEU> starten — PG spielt WAL bis zur Zielzeit ein und
#    promotet dann. Danach prüfen (Daten VOR der Zielzeit da, danach nicht) und
#    erst dann api/caddy wieder hochfahren.
```

> ⚠️ **Rollen/Passwörter:** Das physische Backup enthält den gesamten Cluster-Zustand
> inkl. Rollen — anders als das logische Dump ist hier **kein** vorheriger
> `migrate.sh`-Lauf nötig. Nach dem Promoten ggf. `migrate.sh` idempotent laufen
> lassen, falls die Zielzeit **vor** neueren Migrationen liegt.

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
Den **PITR-Drill** analog (baut eine eigene temporäre Instanz, fasst die echte DB
NICHT an — läuft daher als DB-/postgres-Nutzer, NICHT als root):
```bash
su postgres -c 'PGBIN=/usr/lib/postgresql/16/bin bash deploy/pitr-drill.sh'
# erwartet zum Schluss: "✅ PITR-DRILL BESTANDEN"
```
Den **Verschlüsselungs-Drill** (nutzt die laufende Wegwerf-DB, erzeugt ein
ephemeres age-Schlüsselpaar selbst):
```bash
# ⚠️ ZERSTÖRT die Ziel-DB (Default wartungsmanager) — nur gegen eine Wegwerf-DB!
PGHOST=localhost PGUSER=postgres PGPASSWORD=… bash deploy/backup-crypt-drill.sh
# erwartet zum Schluss: "✅ VERSCHLÜSSELUNG-DRILL BESTANDEN"
```
Empfehlung: die Drills regelmäßig (z. B. quartalsweise) und nach jeder Schema-/
Backup-Änderung laufen lassen — ein ungetestetes Backup ist kein Backup.

## Grenzen / offen
- Die Drills nutzen die **Dev-Rollenpasswörter** (Migration 002). Im Betrieb setzt
  `migrate.sh` sie aus Secrets; der Recovery-Ablauf ist identisch.
- **PITR ist eingerichtet und per Drill bewiesen.** Die *Compose-Verdrahtung*
  selbst (archive_mode im Container, pg_basebackup über das interne Netz) ist hier
  nur konfigurations-, nicht containergeprüft — auf dem Zielserver einmal end-to-end
  verifizieren: `docker compose … up -d`, dann `docker compose exec backup bash
  /usr/local/bin/backup.sh basebackup` und prüfen, dass `wal_archive/` WAL-Segmente
  UND `wal_archive/base/base-*` enthält.
- **RPO/RTO:** Mit PITR liegt das Datenverlustfenster nahe 0 (letztes archiviertes
  WAL-Segment); ohne PITR — nur Dump — bis ~24 h. WAL werden erst beim Segmentwechsel
  archiviert; wer auch das schließen will, setzt zusätzlich `archive_timeout`.
