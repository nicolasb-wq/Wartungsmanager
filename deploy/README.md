# Deploy (Phase D) — Wartungsmanager auf einem Server (z. B. Hetzner)

Vier Container plus ein Backup-Dienst, orchestriert über `compose.prod.yml`:

| Dienst     | Image / Build                     | Aufgabe |
|------------|-----------------------------------|---------|
| `postgres` | `postgres:16`                     | Daten (RLS), persistentes Volume `pgdata` |
| `migrate`  | `postgres:16` + `migrate.sh`      | einmaliger, **idempotenter** Schema-Lauf + Rollen-Passwörter |
| `api`      | `Dockerfile.api` (.NET + Node + Chromium) | REST-API, Jobs (Hangfire), PDF-Rendering |
| `caddy`    | `Dockerfile.frontend` (Vite-Build → Caddy) | SPA ausliefern, `/api`+`/health`+`/health/ready` proxen, **Auto-HTTPS** |
| `backup`   | `postgres:16` + `backup.sh`       | nächtliches `pg_dump` mit Rotation |

Warum das API-Image so gebaut ist: Das Protokoll-PDF (C2/ADR-0006) rendert über
Playwright/Chromium. Das Runtime-Image ist deshalb das offizielle
**Microsoft-Playwright-Image** (Node + Chromium + System-Libs) und die .NET-App
wird **self-contained** publiziert — so braucht das Runtime-Image keine
.NET-Runtime, und beide Basis-Images kommen von `mcr.microsoft.com`.

## Voraussetzungen

- Ein Server (Ubuntu 22.04/24.04) mit **Docker + Docker Compose v2**.
- Eine Domain, deren **A-Record auf die Server-IP** zeigt (für Let's-Encrypt).
- Offene Ports **80** und **443**.

## Erststart

```bash
git clone <repo> && cd wartungsmanager

cp deploy/.env.example deploy/.env
# Secrets erzeugen und eintragen:
#   openssl rand -base64 48   # je für JWT, Feed, DB-Passwörter
$EDITOR deploy/.env           # mind. WM_DOMAIN + Mail + alle CHANGEME-Werte

# PFLICHT vor dem ersten Start: prüft, dass keine CHANGEME/Beispielwerte stehen bleiben.
# Insbesondere Mail ist in Produktion NICHT optional — ohne WM_MAIL_HOST/WM_MAIL_FROM startet
# die API nicht, und weil Caddy von einer gesunden API abhängt, käme die ganze Seite nicht hoch.
bash deploy/preflight.sh

docker compose --env-file deploy/.env -f deploy/compose.prod.yml up -d --build
```

Ablauf beim Start: `postgres` wird gesund → `migrate` spielt alle Migrationen ein
und setzt die Rollen-Passwörter → `api` startet (wartet auf `migrate`) → `caddy`
holt automatisch das TLS-Zertifikat. Danach: **https://DEINE-DOMAIN** öffnen →
„Registrieren" → der C5-Kernpfad läuft (Kunde → Anlage → Plan → Protokoll → PDF).

## Updates / neue Migrationen — OHNE Ausfall

```bash
git pull
./deploy/rollout.sh
```

**Der Nutzer merkt davon nichts.** Es laufen zwei API-Instanzen (`api_blue`,
`api_green`) unter dem gemeinsamen Netzwerk-Alias `api`; Caddy verteilt darauf und
prüft laufend `/health/ready`. `rollout.sh` baut, migriert und ersetzt dann die
Instanzen **nacheinander** — die jeweils andere bedient durchgehend weiter.

Damit dabei wirklich keine Anfrage verlorengeht, meldet eine Instanz beim
Beenden zuerst „nicht bereit" und bedient noch 8 Sekunden weiter
(`GracefulDrain`, Program.cs). Caddy nimmt sie in dieser Zeit aus dem
Lastausgleich, *bevor* sie Verbindungen ablehnt.

> `docker compose … up -d --build` **ersetzt beide Instanzen gleichzeitig** und
> erzeugt damit genau den Ausfall, den `rollout.sh` vermeidet. Für Updates immer
> das Skript nehmen.

Schlägt eine Instanz beim Hochfahren fehl, bricht `rollout.sh` sofort ab und lässt
die andere in Ruhe: der Betrieb läuft dann auf der alten Version weiter, statt halb
umgestellt zu sein.

### Migrationen müssen rückwärtskompatibel sein

Zwischen „migriert" und „beide Instanzen neu" arbeiten alte und neue
Programmversion einige Sekunden auf **demselben** Schema. Deshalb gilt
*erweitern jetzt, aufräumen im nächsten Release*:

| Release | erlaubt |
|---|---|
| N | Spalte/Tabelle **hinzufügen** (nullable oder mit `DEFAULT`), `CHECK … NOT VALID` |
| N+1 | Altes **entfernen** — jetzt liest es keine laufende Version mehr |

Der CI-Wächter `db/tools/rolling-migration-guard.py` erzwingt das für alle
Migrationen ab `067`. Braucht ein Schritt wirklich einen Ausfall, wird das
ausdrücklich in der Migrationsdatei vermerkt:

```sql
-- deploy: wartungsfenster (Begründung)
```

### Datenbank-Wartung

Ein PostgreSQL-Neustart (Minor-Upgrade, z. B. 16.3 → 16.4) trifft beide Instanzen
gleichzeitig — für ~10–30 Sekunden ist die API nicht bereit. Der Client
überbrückt das: lesende Anfragen und schreibende **mit** Idempotency-Key werden
kurz wiederholt (`client.ts`), der Nutzer sieht eine Verzögerung statt eines
Fehlers. Schreibende ohne Idempotency-Key werden bewusst **nicht** wiederholt —
sie könnten sonst doppelt ausgeführt werden.

### Was auf EINEM Server nicht geht

Ehrlich benannt, damit niemand sich in Sicherheit wiegt:

- **Neustart des Betriebssystems / Kernel-Update** — trifft alles auf der Maschine.
  Dagegen hilft nur eine zweite Maschine.
- **Ausfall der Maschine selbst.** Dafür gibt es Backups und PITR (siehe unten),
  aber keine automatische Übernahme.
- **Ein zweites, gleichzeitig SCHREIBENDES System** (Ausweichsystem mit
  Rückschaltung der Daten) ist für dieses Produkt **kein** gangbarer Weg: Rechnungs-,
  Angebots- und Vertragsnummern werden fortlaufend je Betrieb vergeben
  (`organization.next_invoice_number` + `UNIQUE (organization_id, number)`), und
  eine bereits gestellte Rechnungsnummer ist nach §14 UStG/GoBD nicht mehr
  änderbar. Dazu kommen `ux_protocol_task` (genau ein revisionssicheres Protokoll
  je Wartung) und `ex_task_technician_no_overlap` (keine Doppelbuchung) — beide
  Regeln setzen **einen** schreibenden Stand voraus. Zwei Systeme erzeugen
  Konflikte, die sich hinterher nicht mehr auflösen lassen.
- **Der Techniker im Feld ist davon ohnehin unberührt:** die App arbeitet offline
  weiter (Outbox in IndexedDB) und synchronisiert danach — das ist das
  Ausweichsystem, und zwar eines ohne Konflikte, weil die Nummernvergabe beim
  Primärsystem bleibt.

`migrate` ist idempotent (Tracking-Tabelle `schema_migrations`): nur **neue**
Migrationsdateien werden angewendet, bereits angewendete übersprungen. Migrationen
sind append-only — Schemaänderungen als **neue** `db/migrations/NNN_*.sql`-Datei,
nie bestehende editieren (der Lauf warnt bei geänderter Checksumme).

## Backups & Restore

Der `backup`-Dienst schreibt täglich ~03:30 ein `pg_dump` nach dem Volume
`backups` (Aufbewahrung `BACKUP_KEEP_DAYS`). Einzel-Dump von Hand:

```bash
docker compose -f deploy/compose.prod.yml exec backup backup.sh once
```

Restore über `restore.sh` (Gegenstück, mit Sicherheitsabfrage; `FORCE=1`
überspringt sie). Wählt ohne Argument das jüngste Dump, `--clean` im Dump
droppt+erzeugt die Objekte selbst:

```bash
docker compose -f deploy/compose.prod.yml exec -e FORCE=1 backup restore.sh latest
docker compose -f deploy/compose.prod.yml restart api_blue api_green   # frische Pool-Verbindungen
```

Bei **komplettem** Verlust (leerer Cluster) zuerst `migrate` laufen lassen —
`pg_dump` sichert GRANTs/RLS, aber nicht die Rollen `wm_app`/`wm_migrator`.
Der Restore-Weg ist end-to-end geprüft (Schema + Daten + GRANTs + RLS zurück).

**Off-Site dringend empfohlen** (ein Server-Ausfall darf nicht Daten UND Backup
treffen). Zwei Wege, beide über `deploy/offsite-sync.sh` (spiegelt nur die
`wartungsmanager-*.sql.gz`, `--checksum`; `OFFSITE_MODE=sync` mirrort das lokale
Rotationsfenster, `copy` löscht nie):

1. **Host-Cron** (rclone auf dem Server, kein Container):
   ```bash
   rclone config                       # einmalig: Remote "s3"/"b2" anlegen
   # /etc/cron.d/wm-offsite:
   # Volume-Name = <compose project name>_backups; compose.prod.yml setzt
   # explizit `name: wartungsmanager` → Volume `wartungsmanager_backups`.
   30 4 * * * root RCLONE_REMOTE=s3:mein-bucket/wm-backups \
     BACKUP_DIR=/var/lib/docker/volumes/wartungsmanager_backups/_data \
     bash /opt/wartungsmanager/deploy/offsite-sync.sh
   ```
2. **Compose-Profil** (rclone-Container, alles in Compose):
   ```bash
   mkdir -p deploy/rclone && rclone config --config deploy/rclone/rclone.conf
   # in deploy/.env: RCLONE_REMOTE=s3:mein-bucket/wm-backups
   docker compose -f deploy/compose.prod.yml --profile offsite up -d
   ```
   Der `offsite`-Dienst läuft nur MIT `--profile offsite` (Default-Deploy unberührt).
   `deploy/rclone/` steht in `.gitignore` — die Credentials nie committen.

Der Sync-Weg ist geprüft (erstmalig, idempotent, Rotation spiegelt Löschungen).

## Betrieb

- Logs: `docker compose -f deploy/compose.prod.yml logs -f api_blue api_green`
- Health: `curl -fsS https://DEINE-DOMAIN/health` → `{"status":"ok"}`
- Caddyfile lokal prüfen: `docker run --rm -v "$PWD/deploy/Caddyfile:/c" caddy:2-alpine caddy validate --config /c`

## In DIESER Sandbox verifiziert (echte Läufe, kein „müsste gehen")

- ✅ **API-Image gebaut** (`deploy/Dockerfile.api`, nur MCR + npmjs) — 4,09 GB.
- ✅ **PDF-Rendering IM Image** bewiesen: `render-pdf.mjs` erzeugt im Container ein
  gültiges PDF (`%PDF`, Chromium unter `/ms-playwright/chromium-1194`).
- ✅ **API-Container bootet in Prod-Konfig** (Jobs an): `/health` = ok, Hangfire
  legt seine 12 Tabellen im `hangfire`-Schema an (Migration 019).
- ✅ **Voller C5-Kernpfad grün GEGEN den containerisierten API** (Browser →
  Registrieren → … → signiertes PDF, ~38 KB) — der Deploy-Artefakt rendert echt.
- ✅ **`migrate.sh` idempotent**: 16 neu, beim zweiten Lauf 0 neu / 16 vorhanden.
- ✅ **Frontend-Build** (`VITE_API_MODE=real npm run build`) grün, `dist/` 368 KB.

### NICHT in der Sandbox lauffähig (kein Mangel der Artefakte)

- `docker compose up` als Ganzes: `postgres:16` und `caddy:2-alpine` liegen auf
  **Docker Hub**, das die Egress-Policy dieser Sandbox blockt (403 auf die
  Blob-CDN). Auf einem normalen Server (Hetzner) ziehen diese Images regulär.
  Die API wurde deshalb hier gegen ein **natives** PostgreSQL 16 verifiziert
  (identische Migrationen, identische Rollen), das Frontend über `caddy validate`
  bzw. den nachgewiesenen Vite-Build.

## Bekannte Punkte

- Transitiv zieht `Hangfire.PostgreSql` ein altes `Newtonsoft.Json` (Advisory
  NU1903) herein. Betrifft nur die interne Job-Serialisierung; ein Pin auf eine
  neuere Version ist ein sinnvoller Folgeschritt (eigener Slice).
