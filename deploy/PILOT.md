# Pilotbetrieb (D4) — Runbook

Ziel von D4: **ein echter Betrieb** nutzt Wartungsmanager produktiv, **im
Testmodus** (keine E-Mails an echte Kunden), mit einer **Feedbackschleife**.

Dieses Runbook setzt auf `deploy/README.md` (Container/Compose/TLS/Backup) auf und
beschreibt den Weg von „Server steht" bis „Pilot läuft und gibt Feedback".

> Was NICHT aus dieser Repo heraus automatisierbar ist: einen echten Server
> mieten, die Domain kaufen/DNS setzen und einen echten Pilotbetrieb gewinnen.
> Das sind deine Schritte. Alles Softwareseitige (sichere Deploybarkeit,
> Testmodus, Go-Live-Nachweis) ist hier fertig und verifiziert.

---

## 0. Preflight-Checkliste (vor dem ersten echten Kunden)

- [ ] Server (Ubuntu 22.04/24.04), Docker + Compose v2, Ports 80/443 offen.
- [ ] Domain-A-Record zeigt auf die Server-IP (für Let's-Encrypt).
- [ ] `deploy/.env` ausgefüllt — **echte** Secrets, nie committen (exakte Namen
      aus `deploy/.env.example`; `bash deploy/preflight.sh` prüft sie):
      `POSTGRES_SUPERUSER_PASSWORD`, `WM_APP_PASSWORD`, `WM_MIGRATOR_PASSWORD`,
      `WM_JWT_SECRET` (≥32 Zeichen, zufällig), `WM_FEED_SECRET` (zufällig),
      `WM_DOMAIN`, `WM_ACME_EMAIL`, ggf. `WM_MAIL_*` (SMTP).
- [ ] Backups aktiv und **einmal wiederhergestellt getestet** (`backup.sh` +
      Restore-Probe auf eine Wegwerf-DB) — ein ungetestetes Backup ist keins.
- [ ] `Jobs__Enabled=true` in der API (Standard im Image) → Erinnerungen/Digest laufen.

## 1. Deploy

```bash
git clone <repo> && cd wartungsmanager
cp deploy/.env.example deploy/.env && $EDITOR deploy/.env
bash deploy/preflight.sh                                     # .env vollständig? (Secrets/Domain)
docker compose -f deploy/compose.prod.yml --env-file deploy/.env up -d --build
docker compose -f deploy/compose.prod.yml logs -f migrate   # Migrationen grün?
```

Das ist der ERSTE Start. Für jedes weitere Update `./deploy/rollout.sh` nehmen —
das ersetzt die beiden API-Instanzen nacheinander, sodass der Betrieb durchgehend
erreichbar bleibt (siehe deploy/README.md).

`preflight.sh` prüft, dass alle Secrets/Domain gesetzt sind (keine `CHANGEME`-
Platzhalter, Geheimnisse ≥ 32 Zeichen) — spart die kryptischen Container-Abbrüche,
die ein vergessenes `WM_JWT_SECRET` sonst erst beim Boot auslöst. Caddy wartet dank
Container-Healthcheck (`/health/ready`), bis die API die DB wirklich erreicht.

Caddy holt automatisch ein TLS-Zertifikat für `WM_DOMAIN`. Prüfen:

```bash
curl -fsS https://$WM_DOMAIN/health         # {"status":"ok"}    Liveness (Prozess)
curl -fsS https://$WM_DOMAIN/health/ready    # {"status":"ready"} Readiness (DB-Verbindung)
```

`/health/ready` schlägt fehl, solange die API die Datenbank nicht erreicht
(falsches `WM_APP_PASSWORD`, Migrationslauf noch nicht durch) — der schnellste
Weg, ein DB-Problem VOR dem Smoke-Test zu erkennen.

## 2. Go-Live-Smoke-Test (der harte Nachweis „arbeitsfähig")

Bevor ein echter Kunde angelegt wird — den Kernpfad gegen die LIVE-URL fahren
(registriert eine eigene Wegwerf-Org, rührt keine echten Daten an):

```bash
node deploy/smoke-test.mjs https://$WM_DOMAIN
```

Grün heißt: Registrieren → Kunde → Anlage → Plan → Aufgabe → Protokoll (signiert)
→ **PDF gerendert**. Erst wenn das grün ist, geht es an den Pilotbetrieb. (Der
Smoke-Test eignet sich auch als Cron-Health-Probe.)

## 3. Ersten Admin des Pilotbetriebs anlegen

Über die UI unter `https://$WM_DOMAIN` **Registrieren** wählen: Betriebsname,
E-Mail, Passwort. Damit entsteht die Org des Pilotbetriebs mit diesem Nutzer als
**Administrator**. Weitere Nutzer/Techniker legt der Admin unter
**Einstellungen → Benutzer** an (füllt die Techniker-Dropdowns in „Aufgaben"/„Heute").

## 4. Testmodus bestätigen (Sicherheitsnetz)

Neue Orgs starten **im Testmodus** (DB-Default). In der App erscheint oben das
Banner „**Testmodus aktiv**": externe Erinnerungs-E-Mails gehen an die
Betriebsadresse statt an Kunden. So kann der Pilot alles gefahrlos durchspielen
(Kunden importieren, Pläne anlegen, Erinnerungen entstehen lassen) **ohne dass
ein echter Kunde eine Mail bekommt**. Sichtbar/prüfbar unter
**Einstellungen → Versand**.

Daten-Onboarding des Pilotbetriebs:
- Kunden per **CSV-Import** (Kunden-Seite) oder von Hand.
- Objekte/Anlagen je Kunde, Wartungspläne mit Intervall/bevorzugtem Monat.
- Erste Wartungen über „Heute"/„Aufgaben" durchführen → Protokoll + PDF.
- Optional: Kalender-Abo (Einstellungen → Kalender-Abo) in Google/Outlook testen.

## 5. Feedbackschleife

- Fester Kanal (z. B. wöchentlicher Anruf/Chat) + ein Notizdokument je Woche:
  „Was hat gefehlt / genervt / überrascht?".
- Server-Logs im Blick: `docker compose -f deploy/compose.prod.yml logs -f api_blue api_green`
  (Fehler, langsame PDFs, fehlgeschlagene Jobs).
- Jeden bestätigten Mangel als eigenen Slice mit Test einplanen (Arbeitsprinzip:
  vertikale Scheiben, kein Sammel-Refactor).

## 6. Scharfschalten (erst wenn der Pilot bereit ist)

Wenn der Betrieb echte Kunden-Erinnerungen will:
**Einstellungen → Versand → „Testmodus" deaktivieren** (Admin, mit Rückfrage).
Ab dann gehen Erinnerungen an die echten Kundenadressen (nur an Kunden **mit
E-Mail-Einwilligung** — das erzwingt das SendGate zusätzlich). Rückweg jederzeit
möglich (Testmodus wieder AN).

**Jetzt senden statt bis 03:00 warten:** Der nächtliche Job (`send-reminders`,
03:00) ist die Regel-Automatik. Zum sofortigen Auslösen für den eigenen Betrieb:
**Einstellungen → Versand → „Erinnerungen jetzt senden"** (Admin). Im Testmodus
landet alles an der Betriebsadresse — ideal, um vor dem Scharfschalten zu sehen,
was rausginge. Der Report zeigt `geplant / gesendet / umgeleitet / blockiert`.

Not-Aus für den Betreiber (org-übergreifend, bewusst NICHT in der App): der
globale Kill-Switch in `app_config` — per `psql` als `wm_migrator` setzen, wenn
system­weit sofort kein externer Versand mehr laufen soll.

## 7. Backup & Restore (Disaster-Recovery)

Backups laufen automatisch (`backup`-Dienst, nächtlich, `.sql.gz` ins Volume
`/backups`, Rotation über `BACKUP_KEEP_DAYS`). **Ein Backup zählt erst, wenn der
Restore geprüft ist** — einmal durchspielen, bevor der erste echte Kunde drauf ist:

```bash
# Manuelles Dump (sonst nächtlich automatisch):
docker compose -f deploy/compose.prod.yml exec backup backup.sh once

# Zurückspielen (jüngstes Dump). ACHTUNG: überschreibt die DB.
docker compose -f deploy/compose.prod.yml exec -e FORCE=1 backup restore.sh latest
docker compose -f deploy/compose.prod.yml restart api_blue api_green   # frische Pool-Verbindungen
```

Reihenfolge bei **komplettem** Verlust (leerer Cluster): `postgres` hoch →
`migrate` (legt Rollen `wm_app`/`wm_migrator` + Passwörter an — `pg_dump` sichert
GRANTs/RLS, aber **nicht** die Rollen) → `restore.sh` → `api` neu starten. Danach
`migrate.sh` erneut, falls das Backup vor neueren Migrationen liegt (idempotent).
**Off-Site (dringend empfohlen):** die Dumps zusätzlich entfernt spiegeln —
`deploy/offsite-sync.sh` (rclone) per Host-Cron ODER `docker compose --profile
offsite up -d`. Setup + beide Wege in `deploy/README.md`. Ein Server-Ausfall darf
nicht Daten UND Backup gleichzeitig treffen.

---

### Kurzreferenz

| Aktion | Ort |
|---|---|
| Health | `GET /health` |
| Go-Live-Nachweis | `node deploy/smoke-test.mjs https://<domain>` |
| Erste Org/Admin | UI → Registrieren |
| Techniker anlegen | UI → Einstellungen → Benutzer |
| Testmodus prüfen/schalten | UI → Einstellungen → Versand |
| Backup / Restore | `deploy/backup.sh once` · `FORCE=1 deploy/restore.sh latest` (geprüft) |
| Off-Site-Spiegel | `deploy/offsite-sync.sh` (Host-Cron) oder `--profile offsite` |
| Globaler Not-Aus | `app_config`-Kill-Switch via psql |
