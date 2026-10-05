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

## Zwei Härtungen — inzwischen SCHARFGESCHALTET (WM-01)

> **Stand korrigiert.** Dieser Abschnitt hiess bis WM-01 „Zwei Härtungen, die ich
> NICHT scharfgeschaltet habe" und begründete das damit, dass kein Browser-Durchlauf
> möglich war. Beides ist jetzt aktiv und durch einen Browser-Lauf belegt. Der
> ursprüngliche Vorschlagstext enthielt ausserdem einen Fehler, der die App
> beschädigt hätte — siehe „Was am Vorschlag falsch war".

**Content-Security-Policy.** Aktiv, durchgesetzt (nicht Report-Only).
Quelle der Wahrheit: `frontend/security-headers.mjs`. Gespiegelt in
`deploy/Caddyfile` (Caddy kann kein JS lesen); `vite preview` und der Dev-Server
senden dieselbe Richtlinie, wodurch **alle** Browser-E2E unter der echten CSP laufen.

```
default-src 'self'; base-uri 'self'; object-src 'none'; frame-src 'none';
frame-ancestors 'none'; form-action 'self'; script-src 'self';
style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self';
connect-src 'self'; worker-src 'self'; manifest-src 'self'
```

**Permissions-Policy.** Aktiv:

```
camera=(self), microphone=(self), geolocation=(), payment=(), usb=()
```

### Was am Vorschlag falsch war

1. **`microphone=()` hätte das Diktat abgeschaltet.** Die alte Begründung „Die App
   braucht weder Mikrofon noch Standort noch `getUserMedia`" war zum Zeitpunkt des
   Vorschlags schon überholt: seit ADR-0054 gibt es den Diktier-Knopf über die
   Web-Speech-API, zweimal gemountet in `frontend/src/pages/Protokoll.tsx`
   (Bemerkungsfeld und Mangelbeschreibung). `microphone=()` hätte ihn in den
   Fehlerpfad „Mikrofon-Zugriff wurde abgelehnt" geschickt — still, ohne Fehlermeldung
   im Betrieb. Jetzt `microphone=(self)`.
2. **`camera=()` war ein unnötiges Risiko.** `getUserMedia` kommt im Code nicht vor,
   Fotos laufen über `<input capture>`. Spezifikationsseitig ist der Datei-Dialog
   nicht betroffen, aber Chrome auf Android öffnet ihn per Kamera-Intent, und ohne
   echtes Gerät (WM-08 ist extern blockiert) ist das nicht prüfbar. Ein still
   kaputter Foto-Knopf ist der teuerste Fehler in der Feldarbeit; `camera=(self)`
   erlaubt nur eigenen Code und kostet nichts, weil es kein `<iframe>` gibt.
3. **`upgrade-insecure-requests` fehlt absichtlich.** Der Caddyfile erlaubt
   ausdrücklich `WM_DOMAIN=:80` für lokale Tests, und `vite preview` läuft über
   `http://localhost` — ein Upgrade hätte beides unbenutzbar gemacht. Gegen sslstrip
   schützt der bereits vorhandene HSTS-Header.
4. **`worker-src`/`manifest-src` waren nicht genannt.** Beide fielen über
   `default-src 'self'` zwar richtig zurück, aber ältere Safari-Versionen lösten
   `worker-src` über `child-src` auf — der Service Worker wäre dort still
   ausgefallen. Jetzt explizit.

### Wie es belegt ist

* `frontend/e2e/csp-e2e.mjs` — echtes Chromium: prüft, dass beide Header auf der
  Dokument-Antwort stehen, dass die Richtlinie die Pflicht-Direktiven enthält und
  **kein** `unsafe-inline`/`unsafe-eval` bei `script-src`, dass `microphone=(self)`
  gesetzt ist, und sammelt über 17 Ansichten plus die Befehlspalette jeden
  `securitypolicyviolation`. Im Scharf-Betrieb ist ein einziger Verstoss ein
  Fehlschlag. Erkundungslauf `WM_CSP_MODE=report-only` listet Verstösse nur auf —
  der Prüfweg bleibt für jede künftige Frontend-Änderung wiederholbar.
* `frontend/src/lib/__tests__/securityHeaders.test.ts` — Wächter: `'unsafe-inline'`
  darf ausschliesslich bei `style-src` stehen, und `deploy/Caddyfile` muss
  **wortgleich** dieselbe Richtlinie führen (sonst fährt Produktion eine andere
  Richtlinie als jeder Test). Schlägt auch an, wenn jemand den Caddyfile auf
  Report-Only zurückdreht.
* Die gesamte E2E-Suite läuft seither unter der durchgesetzten CSP, weil der
  Vite-Preview-/Dev-Server sie mitsendet.

### Der Dev-Server laeuft bewusst OHNE diese CSP

Belegt durch einen Lauf, nicht vermutet: `@vitejs/plugin-react` spritzt im
Dev-Betrieb den React-Refresh-Preamble als **Inline-`<script>`** in die HTML.
Unter `script-src 'self'` lehnt der Browser das ab — „Refused to execute inline
script because it violates the following Content Security Policy directive" —
und die App bootet nicht. Im ersten Scharf-Lauf fielen daran **28 von 33**
E2E-Szenarien aus; grün blieben genau die Profile, die `vite preview` benutzen.

Dieses Inline-Script existiert im Produktions-Bundle **nicht** (`vite build`
emittiert nur gehashte externe Module). Die naheliegende „Lösung", `'unsafe-inline'`
bei `script-src` zu ergänzen, hätte den Schutz in **Produktion** aufgehoben, um ein
Werkzeug zufriedenzustellen, das nie ausgeliefert wird. Deshalb:

| Wo | Richtlinie |
|---|---|
| Caddy (Produktion) | scharf |
| `vite preview` (identischer Build) | scharf — hier laufen die Browser-E2E |
| `vite dev` | keine, ausser `WM_CSP_MODE` ist gesetzt |

Folge für die Testdeckung, ehrlich benannt: die Szenarien auf dem Dev-Server
(Kernpfad, die elf Offline-Slices, Fotos, Faktura) laufen **nicht** unter der CSP.
Deshalb prüft `csp-e2e.mjs` die drei Direktiven, von denen jene Pfade abhängen,
direkt im Browser unter der scharfen Richtlinie: ein `blob:`-Bild (Mangel- und
Wartungsfotos), ein `data:`-Bild (Unterschrift) und ein `fetch()` auf den eigenen
Origin (jeder API-Aufruf). Ein E2E-Profil, das die Kernpfade gegen den
Produktions-Build fährt, steht als **WM-13** im Backlog.

### Zwei Dinge, die man dabei wissen muss

* **Keine `<meta http-equiv="Content-Security-Policy">` in `index.html`** — ein
  Hinweis dort erklärt, warum. Eine Meta-CSP wanderte in `dist/` mit und gälte damit
  auch in der nativen Capacitor-Hülle, die die API cross-origin über eine absolute
  `VITE_API_BASE` ruft; `connect-src 'self'` würde dort jeden API-Aufruf abschneiden.
* **`style-src 'unsafe-inline'` bleibt nötig.** 11 Stellen setzen dynamische
  Geometrie per `style={{…}}` (Balkenbreiten in Prozent, `var(--row-h)`,
  `minHeight: 60vh`). Das schärfere `style-src-attr` unterstützt Firefox nicht und
  fällt dort auf `style-src` zurück — die Auslastungsbalken wären kaputt.
  Script-Injektion, der eigentliche Vektor, ist über `script-src 'self'` zu.

### Anpassen

Wert in `frontend/security-headers.mjs` ändern (mit Begründung im Kommentar), dann
`npm run csp:caddy` und die beiden Zeilen in `deploy/Caddyfile` ersetzen, dann
`npx vitest run securityHeaders` und `WM_CSP_MODE=report-only` + `csp-e2e` laufen
lassen, bevor wieder scharfgeschaltet wird.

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
