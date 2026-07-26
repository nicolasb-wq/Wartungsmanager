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

# Zweitprüfung Etappe 6 (Z-27) — dieselbe Falle wie in run-all-e2e.sh: `$!` war die
# PID der Subshell bzw. von npx, nicht die des Vite-Prozesses. Der überlebte das
# Aufräumen und hielt :5173 weiter besetzt — der NÄCHSTE Lauf (auch der Volllauf)
# bekam dann von `wait_for` eine Antwort von diesem FREMDEN, alten Server und testete
# dagegen. Deshalb: ganzen Prozessbaum beenden und die Ports nachweislich freigeben.
kill_baum() {   # kill_baum <pid> — Nachfahren zuerst, dann den Prozess selbst
  local pid="$1" kind
  for kind in $(pgrep -P "$pid" 2>/dev/null); do kill_baum "$kind"; done
  kill "$pid" 2>/dev/null
}

# curl-Code 7 = „konnte nicht verbinden" ⇒ Port frei; alles andere ⇒ besetzt.
port_belegt() {
  curl -s -o /dev/null -m 2 "http://localhost:$1/" >/dev/null 2>&1
  [ $? -ne 7 ]
}

warte_auf_freien_port() {
  local port="$1" i
  for ((i=1; i<=15; i++)); do
    port_belegt "$port" || return 0
    fuser -k -n tcp "$port" >/dev/null 2>&1
    sleep 1
  done
  ! port_belegt "$port"
}

cleanup() {
  echo ">> Räume auf …"
  [ -n "${VITE_PID:-}" ] && kill_baum "$VITE_PID"
  [ -n "${API_PID:-}" ]  && kill_baum "$API_PID"
  wait 2>/dev/null
  for p in 5173 5000; do port_belegt "$p" && fuser -k -n tcp "$p" >/dev/null 2>&1; done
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
# Z-27: ein fremder Server auf dem Port würde den Lauf verfälschen — lieber abbrechen.
warte_auf_freien_port 5000 || { echo "!! Port 5000 belegt und nicht freizubekommen — Abbruch."; exit 1; }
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
warte_auf_freien_port 5173 || { echo "!! Port 5173 belegt und nicht freizubekommen — Abbruch."; exit 1; }
# `exec` + direkter Binärpfad statt npx: so IST $! der Vite-Prozess und kein Starter,
# der beim Beenden ein verwaistes Kind zurücklässt.
( cd "$FRONTEND" && exec env VITE_API_MODE=real "$FRONTEND/node_modules/.bin/vite" --port 5173 --strictPort >"$LOG_DIR/vite.log" 2>&1 ) &
VITE_PID=$!
wait_for "http://localhost:5173/" "Vite" 60 || { tail -40 "$LOG_DIR/vite.log"; exit 1; }

echo ">> (4/5) E2E-Kernpfad im Browser fahren …"
E2E_BASE_URL="http://localhost:5173" node "$FRONTEND/e2e/kernpfad.mjs"
RESULT=$?

echo ">> (5/5) Ergebnis: $([ $RESULT -eq 0 ] && echo GRÜN || echo ROT)"
exit $RESULT
