# ADR-0013: `dev-up.sh` + EIN Migrationspfad (kein initdb.d)

Status: akzeptiert (2026-07-18) · Bezug: docker-compose.yml, dev-up.sh, dev-down.sh, deploy/migrate.sh

## Kontext
Das lokale Aufsetzen bestand aus mehreren, teils fehleranfälligen Handgriffen
(`docker compose up`, warten, migrieren, `dotnet run`, `npm install`, `npm run
dev`). Schlimmer: es gab **zwei widersprüchliche Migrationswege**:

1. `docker-compose.yml` mountete `db/migrations` nach
   `/docker-entrypoint-initdb.d` — PostgreSQL spielte die `*.sql` beim ERSTEN
   Volume-Init **roh** ein, **ohne** die Tracking-Tabelle `schema_migrations`.
2. Produktion/CI nutzen `deploy/migrate.sh` — idempotent, **mit** `schema_migrations`.

Die Folge war ein stiller Footgun: Eine über initdb.d aufgesetzte DB hatte
Tabellen, aber keinen Tracking-Eintrag. Rief man danach `migrate.sh` auf (der
Prod-Pfad, z. B. um eine neue Migration nachzuziehen), hielt es alle Migrationen
für „noch nicht angewandt" und scheiterte an `001` („relation already exists").
Genau dieser Zustand fand sich in der lokalen Dev-DB (19 Tabellen, kein
`schema_migrations`).

## Entscheidung
1. **Der `initdb.d`-Mount entfällt.** Migrationen laufen lokal wie in Produktion
   **ausschließlich** über `deploy/migrate.sh` (getrackt, idempotent). Ein Weg,
   eine Wahrheit.
2. **Neues `dev-up.sh`** orchestriert die ganze lokale Umgebung in einem Befehl:
   PostgreSQL (+ Mailpit) bereitstellen — eine **bereits laufende** Instanz wird
   erkannt und genutzt, sonst via `docker compose` gestartet und auf „ready"
   gewartet —, dann `migrate.sh`, dann API (:5000) und Frontend (:5173,
   real-Modus) als Hintergrundprozesse mit Logs/PIDs unter `.dev/`.
3. **`dev-down.sh`** beendet die Hintergrundprozesse sauber und stoppt die
   compose-Dienste (Daten bleiben).
4. **Footgun-Wächter:** Findet `dev-up.sh` Tabellen ohne `schema_migrations`
   (Alt-/Roh-Stand), bricht es mit klarer Anweisung (`--recreate-db`) ab, statt
   `migrate.sh` kryptisch crashen zu lassen.

## Begründung
- **Dev == Prod:** Derselbe Migrationsmechanismus lokal und live schließt eine
  ganze Klasse „läuft-bei-mir"-Divergenzen aus.
- **Prozessgruppen-Teardown:** API/Frontend werden per `setsid` in einer eigenen
  Prozessgruppe gestartet; `dev-down.sh` beendet die ganze Gruppe. Ohne das
  überlebt Vite (npm→vite→esbuild sind Kindprozesse) das Beenden von npm — real
  beobachtet und deshalb so gelöst.
- **Bring-your-own-PG:** `dev-up.sh` erkennt eine laufende PG-Instanz und nutzt
  sie (statt stur `docker compose` zu erzwingen) — funktioniert auch in
  Umgebungen ohne Docker-Daemon.

## Konsequenzen
- `docker compose up` allein richtet die DB **nicht** mehr ein (kein initdb.d) —
  der dokumentierte Weg ist `./dev-up.sh`. README-Schnellstart entsprechend
  angepasst.
- `.dev/` (Logs + PID-Dateien) ist gitignored.
- Bewiesen (in dieser Session, gegen eine laufende PG-Instanz): Wächter feuert
  beim ungetrackten Alt-Stand; `--recreate-db` migriert 21 Migrationen getrackt;
  zweiter Lauf idempotent (0 neu / 21 vorhanden); API `/health` und Frontend
  (real-Modus über den Vite-Proxy `/api`→:5000) erreichbar; `dev-down.sh` beendet
  API **und** Vite restlos (kein lauschender Port, kein Node/dotnet-Rest).
- Der Docker-Startpfad (`docker compose up -d postgres mailpit`) ist in dieser
  Sandbox mangels Docker-Daemon nicht ausgeführt worden; die Logik ist
  geradlinig (bring-up + `pg_isready`-Warteschleife) und dokumentiert.
