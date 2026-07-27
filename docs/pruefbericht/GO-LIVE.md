# GO-LIVE — vom Server zur laufenden Installation

Zweitprüfung Etappe 5. Stand: 26. Juli 2026.

Diese Datei ist die Reihenfolge für den Tag, an dem es echt wird. Alles, was hier als **belegt**
steht, ist in einer lokalen Generalprobe wirklich gelaufen — nicht abgeschrieben.

---

## Was die Generalprobe belegt hat

Ohne Docker-Daemon in dieser Umgebung konnte der Compose-Stapel nicht hochgefahren werden. Alles,
was ohne ihn geht, ist echt gelaufen:

| Schritt | Ergebnis |
|---|---|
| `preflight.sh` gegen die **unveränderte** Beispieldatei | **rot**, 8 Beanstandungen — alle Platzhalter erkannt, inklusive des neuen Mail-Guards |
| `preflight.sh` gegen eine **vollständig ausgefüllte** Wegwerf-Konfiguration | **grün** |
| Frische Datenbank + alle **51 Migrationen** | durchgelaufen, 31 Tabellen |
| API-Start in **`ASPNETCORE_ENVIRONMENT=Production`** **ohne** `Mail:Host` | **bricht ab** mit Klartext-Begründung (das ist Absicht, Befund Z-02) |
| API-Start in Production **mit** vollständiger Konfiguration | läuft, `/health` = ok, `/health/ready` = 200, `/api/version` = v1 |
| `deploy/smoke-test.mjs` gegen diese Instanz | **grün** — Registrierung, Kunde/Objekt/Anlage, Wartungsplan, Protokoll mit 12 Prüfpunkten, Abschluss mit Signatur, **PDF gerendert (52 767 Bytes)** |
| Rate-Limit auf `/auth/login` mit Produktions-Defaults | greift, **429 nach 9 Fehlversuchen** |
| Restore-Drill (Datenbank verlieren und zurückholen) | **grün**, inkl. Mandantentrennung nach dem Restore |
| Verschlüsselungs-Drill (age) | **grün**, inkl. des Fehlerfalls „Verschlüsselung scheitert ⇒ kein Klartext bleibt liegen" |

**Nicht belegt, weil ohne Docker nicht machbar:** das Zusammenspiel der Container (Startreihenfolge,
Healthchecks, Caddy mit echtem TLS), der Backup-Dienst als Dauerläufer, der Off-Site-Spiegel.

---

## Reihenfolge am Go-Live-Tag

### 1. Vorher (kann Tage früher passieren)

- [ ] **Domain** zeigt per A/AAAA-Record auf den Server. Ohne das bekommt Caddy kein Zertifikat.
- [ ] Ports **80 und 443** offen. Port 80 wird für die ACME-Prüfung gebraucht, nicht nur 443.
- [ ] **Postgres-Port NICHT** nach außen offen (compose bindet ihn bewusst nicht).
- [ ] **SMTP-Zugang** vorhanden und getestet (Host, Port, Benutzer, Passwort, Absenderadresse).
      Ohne ihn **startet die API nicht** — das ist Absicht.
- [ ] Entscheidung: **age-Verschlüsselung** für Backups? Wenn ja, Schlüsselpaar erzeugen, die
      **private** Identität offline verwahren (nicht auf dem Server), nur die Empfängerdatei
      hinterlegen. Verlierst du die private Identität, sind die Backups unwiderruflich unlesbar.

### 2. Konfiguration

```bash
cp deploy/.env.example deploy/.env
# alle CHANGEME ersetzen, Domain, ACME-Mail und SMTP eintragen
bash deploy/preflight.sh
```
Erst weitermachen, wenn der Preflight **grün** ist. Er hat in der Generalprobe alle acht
Platzhalter gefunden — er ist kein Ritual.

### 3. Hochfahren

```bash
docker compose -f deploy/compose.prod.yml up -d --build
docker compose -f deploy/compose.prod.yml ps      # migrate muss "exited (0)" sein, api "healthy"
```
Die Startkette ist so gebaut, dass ein Migrationsfehler den API-Start **blockiert** — das ist
gewollt: lieber kein Start als ein Start gegen ein falsches Schema.

### 4. Beweisen, dass es arbeitet

```bash
node deploy/smoke-test.mjs https://DEINE-DOMAIN
```
Der Test legt eine **eigene Wegwerf-Organisation** an und fasst keine fremden Daten an. Er prüft
den Kernpfad bis zum gerenderten PDF. Läuft er nicht durch, ist das Deployment nicht fertig,
egal wie grün die Container aussehen.

### 5. Erste Einrichtung im Betrieb

- [ ] Ersten Betrieb registrieren (das erste Konto ist Admin).
- [ ] **Zweites Admin-Konto anlegen.** Es gibt keine Selbstbedienung für vergessene Passwörter —
      ohne zweiten Admin sperrst du dich aus. Das ist der wichtigste Punkt dieser Liste.
- [ ] Betriebsdaten und Rechtstexte füllen (Impressum, Datenschutz, AGB) — sonst tragen PDFs und
      Mails leere Felder.
- [ ] **Testmodus zunächst AN lassen** (Einstellungen → Erinnerungen). Alle Kundenmails gehen dann
      an die Betriebsadresse. Erst abschalten, wenn eine Probe-Erinnerung und eine Probe-Mahnung
      richtig aussahen.
- [ ] Techniker anlegen, einem eine Aufgabe zuweisen, auf dem Handy durchspielen
      (`GERAETE-CHECKLISTE.md`).

### 6. Am Tag danach

- [ ] `docker compose -f deploy/compose.prod.yml ps` — der **backup**-Dienst muss `healthy` sein.
      Der Healthcheck wird rot, sobald der letzte erfolgreiche Dump älter als 36 Stunden ist
      (Befund Z-11: vorher sah ein dauerhaft scheiterndes Backup aus wie ein funktionierendes).
- [ ] `ls -la` im Backup-Volume: liegt ein Dump von heute Nacht? Bei aktiver Verschlüsselung endet
      er auf `.age`.
- [ ] Wenn Off-Site aktiv: `bash deploy/offsite-sync.sh` von Hand und die Zeile
      „Abgleich: N Dump(s) lokal, M im Ziel" lesen. Steht dort `M = 0`, bricht das Skript jetzt ab
      (Befund Z-10 — vorher meldete es Erfolg, obwohl nichts übertragen wurde).
- [ ] Prüfen, dass die Nachtjobs gelaufen sind (Logs der API: `Job … starte für N Organisation(en)`).

### 7. Einmal im Quartal

- [ ] **Nach ~90 Tagen: `WM_RESCHEDULE_ACCEPT_LEGACY=false`** setzen (bzw.
      `Reschedule__AcceptLegacyTokens=false`). Damit endet die Übergangsfrist für die alten
      Verschiebe-Links ohne Ablaufdatum (Befund Z-5). Vorher im API-Log nachsehen: solange dort
      noch „Alt-Token (ohne Ablauf) … benutzt" auftaucht, sind alte Mails im Umlauf.
- [ ] `bash deploy/restore-drill.sh` — ein Backup, das man nie zurückgespielt hat, ist kein Backup.
- [ ] Bei aktiver Verschlüsselung zusätzlich `bash deploy/backup-crypt-drill.sh`.
- [ ] `bash deploy/pitr-drill.sh`, falls PITR genutzt wird (**in dieser Prüfung nicht gefahren**).

---

## Zwei Härtungen, die ich NICHT scharfgeschaltet habe

Beide sind sinnvoll, beide kann ich hier nicht prüfen (kein Docker, kein echtes TLS), und eine
falsch gesetzte Richtlinie macht die App unbedienbar. Deshalb als Vorschlag mit Prüfweg, statt
ungetestet ausgeliefert.

**Content-Security-Policy.** Die App rendert vom Nutzer eingegebene Texte (Kundennamen,
Positionstexte) in HTML und PDF. Das Escaping ist da und getestet; eine CSP ist die zweite Reihe.
Vorschlag für den `header`-Block in `deploy/Caddyfile`:

```
Content-Security-Policy-Report-Only "default-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'"
```

Zuerst **Report-Only**, dann in der Browser-Konsole prüfen, ob beim Fotografieren, beim
PDF-Download und im Offline-Betrieb etwas blockiert würde. Erst wenn dort nichts mehr auftaucht,
auf `Content-Security-Policy` umstellen. `blob:` bei `img-src` ist nötig (Mangelfotos),
`'unsafe-inline'` bei `style-src` wegen der Inline-Styles von React/Tailwind.

**Permissions-Policy.** Die App braucht weder Mikrofon noch Standort noch `getUserMedia`
(Fotos laufen über den System-Dialog `<input capture>`):

```
Permissions-Policy "camera=(), microphone=(), geolocation=(), payment=(), usb=()"
```

Nach dem Setzen einmal ein Mangelfoto aufnehmen — bestätigt, dass der Dateidialog davon
unberührt bleibt.

---

## Was am Go-Live-Tag NICHT geht

Ehrlich vorweg, damit es keine Überraschung wird:

- ~~Kein Konto-Löschen in der App~~ — **erledigt** (Befund Z-25, Etappe 6). Einstellungen →
  „Betrieb und Konto löschen", 30 Tage Widerrufsfrist. Für das Data-Safety-Formular bei Google
  brauchst du den Link `https://DEINE-DOMAIN/einstellungen` **und** die Angabe, dass
  Rechnungsbelege aus steuerrechtlichen Gründen anonymisiert aufbewahrt werden
  (`IOS-UEBERGABE.md`).
- **Keine iOS-App.** Braucht einen Mac mit Xcode 26+ (`IOS-UEBERGABE.md`).
- **Keine Android-App bewiesen.** Der Build ist hier an der Egress-Richtlinie gescheitert
  (`ZWEITPRUEFUNG.md`, Etappe 3); die Verdrahtung steht, der Nachweis fehlt.
- **PITR-Drill nie gefahren.** Restore- und Verschlüsselungs-Drill sind grün, der
  Point-in-Time-Recovery-Drill steht aus.

---

## Totalprüfung v2 — Etappe F (2026-07-27)

### Lokale Generalprobe (belegt)
Frische Wegwerf-DB → **56 Migrationen sauber** empty→current → API (Release) gebaut + gestartet
→ Durchstich grün: `/health` `{"status":"ok"}`, `/api/version` `{"api":"v1","minClient":"0.0.0"}`,
`/auth/register` liefert einen JWT, `/me` liefert den Nutzer (Rolle admin, eigene Org). Das ist
alles, was ohne Docker-Daemon lokal beweisbar ist; die echte Compose-Generalprobe braucht den Server.

### Deploy-Konfig-Prüfung (`deploy/`, war vorher nicht v2-geprüft)
Kein A-Blocker. Sauber bestätigt: Postgres nur intern (nur Caddy hat Host-Ports), migrate läuft
fail-closed VOR der API (`service_completed_successfully`), Rollentrennung real (API bekommt nie
das Superuser-Passwort), Code-Guards fail-closed (JWT/Feed/Migrator/**Mail** fehlen ⇒ Startabbruch),
Backup/Restore/PITR sind ECHTE Round-Trip-Drills. Behoben:
- **HSTS fehlte** (Caddy sendet es nicht von selbst — der Kommentar behauptete es). `Strict-Transport-Security`
  ergänzt ⇒ schützt die erste getippte `http://`-Anfrage gegen sslstrip.
- **„Mail optional"-Widerspruch**: Code bricht in Produktion ohne `WM_MAIL_HOST`/`WM_MAIL_FROM` ab,
  aber `.env.example`/compose nannten Mail „optional". Doku auf **Pflicht** korrigiert, `WM_MAIL_HOST`
  bekommt einen `CHANGEME`-Marker, `preflight` in den README-Erststart aufgenommen.
- **preflight** weist jetzt Platzhalter-/Beispiel-Mailwerte ab (belegt: gegen `.env.example` ROT mit
  Mail-Hinweis, gegen ein echtes `.env` GRÜN).
- **Backup-Healthcheck** `start_period` 26h → 30h (erster automatischer Dump kann bis ~27h nach Deploy
  liegen; kein Kaskaden-Effekt, aber sonst falsch-rot).

### Braucht real Server/Domain (nicht hier beweisbar)
Echte TLS-Ausstellung (ACME), `restore-drill.sh`/`pitr-drill.sh`/`offsite-sync.sh` einmal gegen echte
Postgres + Bucket fahren (Skripte sind stimmig, aber manuell — `PILOT.md` sagt es), Compose-Gesamtlauf.
