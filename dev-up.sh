#!/usr/bin/env bash
# dev-up.sh — Ein-Befehl-Start der lokalen Entwicklungsumgebung.
#
# Nimmt dir die immer gleichen Handgriffe pro Session ab:
#   1. PostgreSQL (+ Mailpit) bereitstellen — vorhandene Instanz nutzen ODER
#      via `docker compose` starten und auf „ready" warten.
#   2. Migrationen anwenden — GENAU der Produktionspfad: deploy/migrate.sh mit
#      schema_migrations-Tracking (nicht der alte initdb.d-Rohpfad; siehe
#      docs/decisions/ADR-0013). Idempotent: schon angewandte Migrationen werden
#      übersprungen.
#   3. API (:5000) und Frontend (:5173, real-Modus) im Hintergrund starten,
#      Logs + PIDs unter .dev/, auf /health bzw. den Vite-Port warten.
#
# Mehrfach ausführbar. Stoppen: ./dev-down.sh
#
# Flags:
#   --infra-only     nur PG (+Mailpit) + Migrationen, kein API/Frontend
#   --no-frontend    API starten, aber kein Vite-Dev
#   --mock           Frontend im Mock-Modus (ohne Backend-Aufrufe) starten
#   --recreate-db    DB vorher DROPpen und frisch migrieren (Datenverlust!)
#   -h | --help      diese Hilfe
#
# Umgebung (Defaults passen zu docker-compose.yml):
#   PGHOST(localhost) PGPORT(5432) PGUSER(postgres) PGPASSWORD(devpassword)
#   PGDATABASE(wartungsmanager) API_URL(http://localhost:5000) FRONTEND_PORT(5173)
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$REPO_ROOT"

# --- Konfiguration (Env-Overrides gewinnen) -------------------------------
PGHOST="${PGHOST:-localhost}"
PGPORT="${PGPORT:-5432}"
PGUSER="${PGUSER:-postgres}"
PGPASSWORD="${PGPASSWORD:-devpassword}"
PGDATABASE="${PGDATABASE:-wartungsmanager}"
API_URL="${API_URL:-http://localhost:5000}"
FRONTEND_PORT="${FRONTEND_PORT:-5173}"
export PGHOST PGPORT PGUSER PGPASSWORD PGDATABASE
# Node sichtbar machen (wie im e2e-Runner), falls nicht schon im PATH.
[ -d /opt/node22/bin ] && export PATH="/opt/node22/bin:$PATH"

INFRA_ONLY=0; NO_FRONTEND=0; FRONTEND_MODE=real; RECREATE_DB=0
while [ $# -gt 0 ]; do
  case "$1" in
    --infra-only)  INFRA_ONLY=1 ;;
    --no-frontend) NO_FRONTEND=1 ;;
    --mock)        FRONTEND_MODE=mock ;;
    --recreate-db) RECREATE_DB=1 ;;
    -h|--help)     sed -n '2,32p' "$0"; exit 0 ;;
    *) echo "Unbekanntes Flag: $1 (siehe --help)"; exit 2 ;;
  esac
  shift
done

DEV_DIR="$REPO_ROOT/.dev"
mkdir -p "$DEV_DIR"

say()  { printf '\033[1;36m>> %s\033[0m\n' "$*"; }
warn() { printf '\033[1;33m!! %s\033[0m\n' "$*"; }
die()  { printf '\033[1;31m!! %s\033[0m\n' "$*" >&2; exit 1; }

psql_super() { PGPASSWORD="$PGPASSWORD" psql -h "$PGHOST" -p "$PGPORT" -U "$PGUSER" "$@"; }

wait_for_url() {  # wait_for_url <url> <name> <tries>
  local url="$1" name="$2" tries="${3:-90}" i
  for ((i=1; i<=tries; i++)); do
    if curl -fsS "$url" >/dev/null 2>&1; then say "$name bereit ($url)"; return 0; fi
    sleep 1
  done
  return 1
}

# --- 1) PostgreSQL bereitstellen ------------------------------------------
if pg_isready -h "$PGHOST" -p "$PGPORT" >/dev/null 2>&1; then
  say "PostgreSQL läuft bereits auf $PGHOST:$PGPORT — nutze bestehende Instanz."
else
  command -v docker >/dev/null || die "PostgreSQL nicht erreichbar und docker fehlt. Bitte PG starten oder docker installieren."
  say "Starte PostgreSQL + Mailpit via docker compose …"
  docker compose up -d postgres mailpit
  for ((i=1; i<=60; i++)); do
    if pg_isready -h "$PGHOST" -p "$PGPORT" >/dev/null 2>&1; then break; fi
    sleep 1
    [ "$i" = 60 ] && die "PostgreSQL wurde gestartet, ist aber nach 60 s nicht ready."
  done
  say "PostgreSQL ready."
fi

# --- 2) Migrationen anwenden (Produktionspfad, getrackt) -------------------
if [ "$RECREATE_DB" = 1 ]; then
  warn "DROPpe und lege $PGDATABASE frisch an (--recreate-db) …"
  psql_super -d postgres -q -c "DROP DATABASE IF EXISTS $PGDATABASE WITH (FORCE)"
  psql_super -d postgres -q -c "CREATE DATABASE $PGDATABASE"
else
  # DB anlegen, falls sie noch gar nicht existiert.
  if ! psql_super -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname='$PGDATABASE'" | grep -q 1; then
    say "Lege Datenbank $PGDATABASE an …"
    psql_super -d postgres -q -c "CREATE DATABASE $PGDATABASE"
  fi
  # Footgun-Wächter: Tabellen aus einem Roh-Apply (ohne Tracking) → migrate.sh
  # würde 001 erneut anwenden und scheitern. Klar melden statt kryptisch crashen.
  has_tables="$(psql_super -d "$PGDATABASE" -tAc "SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name <> 'schema_migrations'")"
  has_tracking="$(psql_super -d "$PGDATABASE" -tAc "SELECT to_regclass('public.schema_migrations') IS NOT NULL")"
  if [ "${has_tables:-0}" -gt 0 ] && [ "$has_tracking" != "t" ]; then
    die "$PGDATABASE enthält Tabellen ohne Migrations-Tracking (alter Roh-/initdb.d-Stand).
   Frisch aufsetzen mit:  ./dev-up.sh --recreate-db"
  fi
fi

say "Wende Migrationen an (deploy/migrate.sh, getrackt) …"
deploy/migrate.sh

if [ "$INFRA_ONLY" = 1 ]; then
  say "Infrastruktur steht. (--infra-only) — PG: $PGHOST:$PGPORT, Mailpit-UI: http://localhost:8025"
  exit 0
fi

# --- 3) API + Frontend im Hintergrund starten ------------------------------
start_bg() {  # start_bg <name> <logfile> <pidfile> -- <cmd...>
  local name="$1" logf="$2" pidf="$3"; shift 3; shift  # drop the literal --
  if [ -f "$pidf" ] && kill -0 "$(cat "$pidf")" 2>/dev/null; then
    say "$name läuft bereits (PID $(cat "$pidf")) — überspringe."
    return 0
  fi
  say "Starte $name …"
  # In EIGENER Session/Prozessgruppe starten (setsid): npm→vite→esbuild bzw.
  # `dotnet run`→Kestrel sind Kindprozesse, die sonst weiterlaufen. Die innere
  # bash schreibt ihre eigene PID (= Gruppenleiter, weil setsid) und exec't dann
  # den Befehl — dev-down.sh beendet damit die ganze Gruppe.
  setsid bash -c 'echo $$ > "$1"; exec "${@:2}"' _ "$pidf" "$@" >"$logf" 2>&1 < /dev/null &
  local i; for i in 1 2 3 4 5 6 7 8; do [ -s "$pidf" ] && break; sleep 0.2; done
}

# API bauen (Fehler früh sichtbar), dann als Hintergrundprozess starten.
say "Baue API …"
dotnet build backend/src/Wm.Api -clp:ErrorsOnly >/dev/null || die "API-Build fehlgeschlagen."
start_bg "API (:5000)" "$DEV_DIR/api.log" "$DEV_DIR/api.pid" -- \
  env ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="$API_URL" \
      dotnet run --project backend/src/Wm.Api --no-build --no-launch-profile
wait_for_url "$API_URL/health" "API" 90 || { warn "API nicht erreichbar — letzte Logzeilen:"; tail -30 "$DEV_DIR/api.log"; die "API-Start fehlgeschlagen."; }

if [ "$NO_FRONTEND" = 0 ]; then
  if [ ! -d frontend/node_modules ]; then
    say "Installiere Frontend-Abhängigkeiten (npm install) …"
    ( cd frontend && npm install )
  fi
  start_bg "Frontend (:$FRONTEND_PORT, $FRONTEND_MODE)" "$DEV_DIR/frontend.log" "$DEV_DIR/frontend.pid" -- \
    env VITE_API_MODE="$FRONTEND_MODE" npm --prefix frontend run dev -- --port "$FRONTEND_PORT" --strictPort
  wait_for_url "http://localhost:$FRONTEND_PORT/" "Frontend" 60 || { warn "Frontend nicht erreichbar — letzte Logzeilen:"; tail -30 "$DEV_DIR/frontend.log"; die "Frontend-Start fehlgeschlagen."; }
fi

# --- Statusbericht ---------------------------------------------------------
echo
say "Entwicklungsumgebung läuft:"
echo "   API        → $API_URL   (Health: $API_URL/health)"
[ "$NO_FRONTEND" = 0 ] && echo "   Frontend   → http://localhost:$FRONTEND_PORT   ($FRONTEND_MODE-Modus)"
echo "   Mailpit-UI → http://localhost:8025   (abgefangene E-Mails)"
echo "   Logs       → tail -f .dev/api.log .dev/frontend.log"
echo "   Stoppen    → ./dev-down.sh"
