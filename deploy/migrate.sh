#!/usr/bin/env bash
# D2 — Idempotenter Migrationslauf für Deploy & lokale Umgebungen.
#
# Wendet db/migrations/*.sql GENAU EINMAL an (Tracking-Tabelle schema_migrations)
# und setzt danach die Rollen-Passwörter aus Secrets (die Migrationen legen die
# Rollen mit DEV-Passwörtern an — im Betrieb werden sie hier überschrieben).
#
# Läuft als PostgreSQL-Superuser: die Migrationen brauchen CREATE ROLE / OWNER TO
# / CREATE EXTENSION. Die App verbindet sich später als wm_app (RLS-gebunden).
#
# Erwartete Umgebung:
#   PGHOST PGPORT PGUSER PGPASSWORD PGDATABASE   (Superuser auf die Ziel-DB)
#   WM_APP_PASSWORD        (neues Passwort für wm_app   — optional, sonst unverändert)
#   WM_MIGRATOR_PASSWORD   (neues Passwort für wm_migrator — optional, sonst unverändert)
#   MIGRATIONS_DIR         (default: <repo>/db/migrations)
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
MIGRATIONS_DIR="${MIGRATIONS_DIR:-$SCRIPT_DIR/../db/migrations}"
export PGDATABASE="${PGDATABASE:-wartungsmanager}"

psql_super() { psql -v ON_ERROR_STOP=1 -q "$@"; }

# 0) Guard: doppelte Nummernpräfixe (z. B. zweimal 016_) laufen sonst in einer nur
# vom Dateinamen abhängigen, willkürlichen Reihenfolge — bei echter Abhängigkeit ein
# stiller Fehler. Lieber hart abbrechen als raten.
dups="$(ls "$MIGRATIONS_DIR"/*.sql | xargs -n1 basename | sed -E 's/^([0-9]+)_.*/\1/' | LC_ALL=C sort | uniq -d)"
if [ -n "$dups" ]; then
  echo "!! FEHLER: doppelte Migrationsnummer(n): $(echo "$dups" | tr '\n' ' ')— jede Nummer nur einmal vergeben."
  exit 1
fi

echo ">> Migrationslauf gegen ${PGDATABASE}@${PGHOST:-localhost}:${PGPORT:-5432} (User ${PGUSER:-postgres})"

# 1) Tracking-Tabelle (im public-Schema, gehört dem Superuser — die App liest sie nie).
psql_super -c "
  CREATE TABLE IF NOT EXISTS schema_migrations (
    filename    text PRIMARY KEY,
    checksum    text NOT NULL,
    applied_at  timestamptz NOT NULL DEFAULT now()
  );"

# 2) Jede Migration prüfen und ggf. anwenden (Ordinal-Reihenfolge = Dateiname).
applied=0; skipped=0
for f in $(ls "$MIGRATIONS_DIR"/*.sql | LC_ALL=C sort); do
  name="$(basename "$f")"
  sum="$(sha256sum "$f" | cut -d' ' -f1)"
  seen="$(psql_super -tA -c "SELECT checksum FROM schema_migrations WHERE filename = '$name'")"

  if [ -n "$seen" ]; then
    if [ "$seen" != "$sum" ]; then
      # Zweitprüfung Etappe 1 (Z-13): Das war nur eine WARNUNG mit `continue` und Exit 0. Folge:
      # eine nachträglich geänderte Migration wird NIE angewandt, der Migrations-Dienst meldet
      # Erfolg, und die API startet gegen ein Schema, das nicht zum Code passt — der Fehler zeigt
      # sich erst irgendwann als merkwürdiges Verhalten im Betrieb. Inkonsistent war es zudem:
      # doppelte Nummern brechen im selben Skript hart ab. Ein Schema-Zweifel ist ein
      # Startabbruch, keine Randnotiz.
      echo "❌ $name wurde nach dem Anwenden GEÄNDERT (Checksumme weicht ab)." >&2
      echo "   Migrationen sind append-only: die Änderung gehört in eine NEUE Datei." >&2
      echo "   In der Datenbank steht: $seen" >&2
      echo "   Auf der Platte steht:   $sum" >&2
      echo "   Ist die Abweichung nachweislich harmlos (z. B. nur Kommentar/Formatierung), kann" >&2
      echo "   der Lauf mit MIGRATE_ALLOW_CHECKSUM_DRIFT=1 erzwungen werden — dann bleibt die" >&2
      echo "   Datei aber weiterhin UNANGEWANDT." >&2
      if [ "${MIGRATE_ALLOW_CHECKSUM_DRIFT:-0}" != "1" ]; then
        exit 1
      fi
      echo "!! MIGRATE_ALLOW_CHECKSUM_DRIFT=1 — Abweichung wird auf ausdrückliche Anweisung ignoriert." >&2
    fi
    skipped=$((skipped+1))
    continue
  fi

  echo "   -> wende an: $name"
  # Ganze Datei als EINE Transaktion (--single-transaction): alles-oder-nichts.
  psql_super --single-transaction -f "$f"
  psql_super -c "INSERT INTO schema_migrations (filename, checksum) VALUES ('$name', '$sum')"
  applied=$((applied+1))
done
echo ">> Migrationen: $applied neu angewendet, $skipped bereits vorhanden."

# 3) Rollen-Passwörter aus Secrets setzen (überschreibt die Dev-Defaults aus 002).
if [ -n "${WM_APP_PASSWORD:-}" ]; then
  psql_super -c "ALTER ROLE wm_app LOGIN PASSWORD '$WM_APP_PASSWORD'"
  echo ">> Passwort für wm_app gesetzt."
fi
if [ -n "${WM_MIGRATOR_PASSWORD:-}" ]; then
  psql_super -c "ALTER ROLE wm_migrator LOGIN PASSWORD '$WM_MIGRATOR_PASSWORD'"
  echo ">> Passwort für wm_migrator gesetzt."
fi

echo ">> Migrationslauf abgeschlossen."
