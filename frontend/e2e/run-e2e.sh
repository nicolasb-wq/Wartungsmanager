#!/usr/bin/env bash
# C5 — Orchestriert den E2E-Kernpfad: frische DB migrieren, API (:5000) und
# Vite-Dev (:5173, real-Modus) starten, kernpfad.mjs im echten Chromium fahren,
# danach alles wieder abräumen. Ein grüner Lauf IST „arbeitsfähig" (NEXT.md C5).
set -uo pipefail

REPO="$(cd "$(dirname "$0")/../.." && pwd)"
FRONTEND="$REPO/frontend"
API_PROJ="$REPO/backend/src/Wm.Api"
DB=wartungsmanager

export PGHOST="${PGHOST:-localhost}"
export PGPORT="${PGPORT:-5432}"
export PGUSER="${PGUSER:-postgres}"
export PGPASSWORD="${PGPASSWORD:-postgres}"
# Node + global installiertes Playwright für das Kernpfad-Skript sichtbar machen.
export PATH="/opt/node22/bin:$PATH"
export NODE_PATH="${NODE_PATH:-/opt/node22/lib/node_modules}"

API_PID=""; VITE_PID=""
LOG_DIR="$(mktemp -d)"

cleanup() {
  echo ">> Räume auf …"
  [ -n "$VITE_PID" ] && kill "$VITE_PID" 2>/dev/null
  [ -n "$API_PID" ]  && kill "$API_PID"  2>/dev/null
  wait 2>/dev/null
  echo "   (Logs unter $LOG_DIR)"
}
trap cleanup EXIT

wait_for() {   # wait_for <url> <name> <tries>
  local url="$1" name="$2" tries="${3:-60}"
  for ((i=1; i<=tries; i++)); do
    if curl -fsS "$url" >/dev/null 2>&1; then echo "   $name bereit."; return 0; fi
    sleep 1
  done
  echo "!! $name nicht erreichbar ($url)"; return 1
}

echo ">> (1/5) Frische DB migrieren …"
psql -q -d postgres -c "DROP DATABASE IF EXISTS $DB WITH (FORCE)" >/dev/null
psql -q -d postgres -c "CREATE DATABASE $DB" >/dev/null
for f in "$REPO"/db/migrations/*.sql; do
  psql -q -d "$DB" -v ON_ERROR_STOP=1 -f "$f" >/dev/null || { echo "!! Migration $(basename "$f") fehlgeschlagen"; exit 1; }
done
echo "   $(ls "$REPO"/db/migrations/*.sql | wc -l) Migrationen eingespielt."

echo ">> (2/5) API bauen und starten (:5000) …"
dotnet build "$API_PROJ" -clp:ErrorsOnly >/dev/null || { echo "!! API-Build fehlgeschlagen"; exit 1; }
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS="http://localhost:5000" \
Jobs__Enabled=false \
Mail__Host="" \
dotnet run --project "$API_PROJ" --no-build --no-launch-profile \
  >"$LOG_DIR/api.log" 2>&1 &
API_PID=$!
wait_for "http://localhost:5000/health" "API" 90 || { tail -40 "$LOG_DIR/api.log"; exit 1; }

echo ">> (3/5) Vite-Dev starten (:5173, real-Modus) …"
( cd "$FRONTEND" && VITE_API_MODE=real npx vite --port 5173 --strictPort >"$LOG_DIR/vite.log" 2>&1 ) &
VITE_PID=$!
wait_for "http://localhost:5173/" "Vite" 60 || { tail -40 "$LOG_DIR/vite.log"; exit 1; }

echo ">> (4/5) E2E-Kernpfad im Browser fahren …"
E2E_BASE_URL="http://localhost:5173" node "$FRONTEND/e2e/kernpfad.mjs"
RESULT=$?

echo ">> (5/5) Ergebnis: $([ $RESULT -eq 0 ] && echo GRÜN || echo ROT)"
exit $RESULT
