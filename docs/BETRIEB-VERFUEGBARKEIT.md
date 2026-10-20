# Verfügbarkeit und Wartung — was heute trägt, und was nicht

Dieses Dokument sagt **ehrlich**, welche Ausfälle der Wartungsmanager heute
abfängt und welche nicht. Es ist bewusst so geschrieben, dass niemand mehr
Sicherheit annimmt, als tatsächlich vorhanden ist.

## Fähigkeitsmatrix

| Ereignis | Merkt der Kunde etwas? | Wodurch |
|---|---|---|
| **Neue Programmversion** (Deploy) | **Nein** | Zwei API-Instanzen, nacheinander ersetzt (`deploy/rollout.sh`) |
| **Schema-Migration** | **Nein** | Nur rückwärtskompatible Schritte, CI-erzwungen |
| **Frontend-/Proxy-Update** | **Nein** | Caddy startet in Millisekunden, hält bestehende Verbindungen |
| **Absturz EINER API-Instanz** | **Nein** | Proxy nimmt sie über die Bereitschaftsprüfung heraus; `restart: unless-stopped` holt sie zurück |
| **PostgreSQL-Neustart** (Minor-Upgrade) | **Kurz** (~10–30 s) | Client wiederholt lesende und idempotente schreibende Anfragen |
| **Techniker ohne Netz** | **Nein** | App arbeitet offline weiter (Outbox), synchronisiert danach |
| **Neustart des Betriebssystems** | **Ja** | — *nicht abgedeckt, siehe unten* |
| **Ausfall der Maschine / Platte** | **Ja** | — *nur Wiederherstellung aus Backup/PITR* |
| **Rechenzentrums-Ausfall** | **Ja** | — *nicht abgedeckt* |

## Was hier ausdrücklich NICHT behauptet wird

- **Ein einzelner Host ist kein hochverfügbares Rechenzentrum.**
- **Zwei Container auf demselben Host sind keine Hardware-Redundanz.** Sie fangen
  Software- und Deployment-Fehler ab, keinen Maschinenausfall.
- **Ein Datenbank-Abzug ist keine laufende Replik**, und eine **Replik ist kein
  Backup**. Der Wartungsmanager hat heute Backup + PITR, **kein** automatisches
  Failover.
- **Bereitschaftsprüfungen allein sind kein Failover.** Sie nehmen eine kranke
  Instanz aus dem Lastausgleich — mehr nicht.
- **Wiederholversuche ohne Idempotenz sind gefährlich.** Deshalb wiederholt der
  Client schreibende Anfragen **nur** mit Idempotency-Key.
- **Blue-Green ohne Schema-Kompatibilität ist kein sicherer Rollback.** Genau
  deshalb erzwingt CI Expand/Contract.

## Warum es kein zweites, gleichzeitig schreibendes System gibt

Die Idee „Ausweichsystem beschreibbar schalten, Daten später zurückspielen" ist für
dieses Produkt **kein gangbarer Weg** — nicht aus Aufwandsgründen, sondern weil ein
Teil der Konflikte hinterher **nicht mehr auflösbar** ist:

| Regel im Datenmodell | Was zwei schreibende Systeme anrichten |
|---|---|
| `organization.next_invoice_number` + `UNIQUE (organization_id, number)` | Beide vergeben dieselbe Rechnungsnummer. Eine gestellte Rechnungsnummer ist nach §14 UStG/GoBD nicht mehr änderbar — der Konflikt bleibt. |
| `ux_protocol_task` | Zwei eingefrorene, hash-versiegelte Protokolle für **eine** Wartung. Der Freeze verbietet genau das Aufräumen, das man dann bräuchte. |
| `ex_task_technician_no_overlap` | Beide buchen denselben Technikerslot; der Kunde hat zwei Terminbestätigungen. |
| append-only `audit_log` | Zwei Reihenfolgen derselben Geschichte. |

Zu jedem Zeitpunkt gibt es deshalb **genau eine** schreibende Wahrheit: die
PostgreSQL-Instanz. Alles andere (zweite API-Instanz, Offline-Client) ist entweder
zustandslos oder synchronisiert *gegen* diese eine Wahrheit.

Der Techniker im Feld ist davon unberührt — die App arbeitet offline weiter. Das
**ist** das Ausweichsystem, und zwar ein konfliktfreies, weil Nummernvergabe und
Eindeutigkeitsregeln beim Primärsystem bleiben.

## Wie es später echte Hochverfügbarkeit wird

Die heutige Struktur verbaut nichts. Für einen zweiten Host kommt dazu:

1. **PostgreSQL-Replik auf Host B** (Streaming-Replikation; `wal_level=replica` und
   die Replikations-Regel in `pg-init-replication.sh` sind bereits vorhanden).
2. **API-Instanzen auf Host B** — der Code ist schon mehrinstanzfähig: kein lokaler
   Dateizustand (Fotos liegen in der Datenbank), Jobs koordiniert Hangfire über die
   Datenbank, Idempotenz liegt in der Datenbank, und der Rate-Limiter teilt sein
   Kontingent über `RateLimiting__Instances` auf.
3. **Lastausgleich vor beiden Hosts** statt Caddy allein.
4. **Kontrolliertes Umschalten der Schreibrolle** (Promotion der Replik) — weiterhin
   *ein* Schreiber, nie zwei.

Punkt 2 ist der teure Teil, und der ist bereits erledigt.

## Betriebs-Handgriffe

| Zweck | Befehl |
|---|---|
| Update ohne Ausfall | `./deploy/rollout.sh` |
| Welcher Stand bedient gerade? | `GET /api/version` → `build`, `instance` |
| Ist eine Instanz bereit? | `GET /health/ready` (503 auch beim Ausklingen) |
| Logs beider Instanzen | `docker compose -f deploy/compose.prod.yml logs -f api_blue api_green` |
| Backup / Restore / PITR | siehe `deploy/README.md` |

Ein zweiter Rollout gleichzeitig ist gesperrt (`/tmp/wm-rollout.lock`); nach dem
Umschalten prüft `rollout.sh` über `/api/version` nach, dass wirklich **nur** der
neue Stand antwortet.
