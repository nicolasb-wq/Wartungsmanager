#!/usr/bin/env bash
# Seq-8 — GESAMMELTE E2E-Regressions-Suite. Fährt ALLE Browser-E2E-Skripte in EINEM
# Lauf gegen eine frische DB + API und meldet am Ende eine Übersicht (grün/rot je
# Skript, Gesamt-Exit). Drei Server-Profile, weil die Tests unterschiedliche
# Voraussetzungen haben:
#   A) Vite-Dev :5173 (real-Modus, proxyt /api→:5000)  — Kernpfad + Online/Offline-Slices
#   B) Vite-Preview :4173 (real-Build MIT Service Worker) — Offline-Reload (SW-Cache)
#   C) Vite-Preview :4173 (Mock-Build, kein Backend)      — Accessibility-Scan (axe-core)
#
# Kein Test-Runner-Framework: bewusst ein Shell-Orchestrator über die eigenständigen
# Node-Skripte (global installiertes Playwright + vorinstalliertes Chromium).
#
# Nutzung:  bash e2e/run-all-e2e.sh   (aus frontend/ oder beliebig — Pfade sind absolut)
#   FILTER=<teilstring>  nur passende Skripte (z. B. FILTER=offline)
set -uo pipefail

REPO="$(cd "$(dirname "$0")/../.." && pwd)"
FRONTEND="$REPO/frontend"
API_PROJ="$REPO/backend/src/Wm.Api"
DB=wartungsmanager
FILTER="${FILTER:-}"

export PGHOST="${PGHOST:-localhost}"
export PGPORT="${PGPORT:-5432}"
export PGUSER="${PGUSER:-postgres}"
export PGPASSWORD="${PGPASSWORD:-postgres}"
export PATH="/opt/node22/bin:$PATH"
export NODE_PATH="${NODE_PATH:-/opt/node22/lib/node_modules}"
export WM_CHROMIUM="${WM_CHROMIUM:-/opt/pw-browsers/chromium}"

# Skript-Kataloge je Profil (Reihenfolge = Ausführungsreihenfolge).
GROUP_DEV=(kernpfad offline-e2e offline-start-e2e offline-browse-e2e
           offline-kunden-e2e offline-asset-e2e offline-photo-e2e
           offline-reschedule-e2e offline-schedule-e2e offline-batch-schedule-e2e
           offline-assign-e2e offline-wphoto-e2e gdpr-pdf-e2e photo-e2e angebote-e2e rechnung-e2e auswertung-e2e lager-e2e material-rechnung-e2e rechtstexte-e2e rechnung-email-e2e mahnwesen-e2e sammel-mahnung-e2e vertrag-e2e passwort-reset-e2e rollen-routen-e2e geraete-zustaende-e2e konto-loeschen-e2e)
GROUP_PREVIEW_REAL=(offline-reload-e2e)
GROUP_PREVIEW_MOCK=(a11y-e2e responsive-e2e reschedule-portal-e2e csp-e2e)

API_PID=""; SRV_PID=""; SRV_PORT=""
LOG_DIR="$(mktemp -d)"
declare -a RESULTS   # "name=0|1" je Skript

# Zweitprüfung Etappe 6 (Z-27) — Server wirklich beenden, statt nur den Starter.
#
# Vorher: `start_server` merkte sich mit `$!` die PID der Subshell, in der `npx vite`
# lief. `npx` startet aber `sh -c vite`, das wiederum `node .../vite` startet. Ein
# `kill $SRV_PID` traf nur npx — der eigentliche Vite-Prozess ÜBERLEBTE und hielt
# seinen Port weiter. Nachgewiesen: nach drei Vollläufen liefen zwei Vite-Prozesse
# seit 1 h 23 min, also seit dem ERSTEN Lauf.
#
# Die Folgen waren schlimmer als „ein Prozess zu viel":
#   * Der nächste `npx vite --port … --strictPort` scheiterte mit „Port already in
#     use" — und `wait_for` bekam trotzdem eine Antwort, nämlich vom FREMDEN Server.
#     Der Lauf testete also fröhlich weiter gegen einen Server aus einem früheren
#     Lauf. In Profil C hieß das: der Mock-Build wurde nie ausgeliefert, die
#     axe-Prüfung lief gegen den real-Build.
#   * Ein tagealter Dev-Server sammelt HMR-Verbindungen jeder je geöffneten Testseite
#     an. Nach ~100 Seiten wird er zäh — das erklärt Zeitüberschreitungen, die NUR im
#     Volllauf und nur nach vorherigen Läufen auftreten, bei identischem Produktcode.
# Deshalb: den ganzen Prozessbaum beenden, danach die Portfreigabe BEWEISEN, und bei
# einem fremden Besetzer hart abbrechen statt still danebenzutesten.
kill_baum() {   # kill_baum <pid> — Nachfahren zuerst, dann den Prozess selbst
  local pid="$1" kind
  for kind in $(pgrep -P "$pid" 2>/dev/null); do kill_baum "$kind"; done
  kill "$pid" 2>/dev/null
}

# Belegt = irgendetwas nimmt die Verbindung an. Bewusst NICHT `curl -f`: die API
# antwortet auf "/" mit 404, das ist trotzdem ein besetzter Port. curl-Code 7 =
# „konnte nicht verbinden" ⇒ frei; alles andere (auch ein Timeout) ⇒ besetzt.
port_belegt() {
  curl -s -o /dev/null -m 2 "http://localhost:$1/" >/dev/null 2>&1
  [ $? -ne 7 ]
}

warte_auf_freien_port() {   # warte_auf_freien_port <port> — true, wenn frei
  local port="$1" i
  for ((i=1; i<=15; i++)); do
    port_belegt "$port" || return 0
    fuser -k -n tcp "$port" >/dev/null 2>&1
    sleep 1
  done
  ! port_belegt "$port"
}

# Bewusst OHNE stop_server: das hier ist der EXIT-Trap, ein `exit` daraus wäre eine
# Rekursion. Hier wird nur beendet und nicht mehr geprüft.
cleanup() {
  if [ -n "${SRV_PID:-}" ]; then kill_baum "$SRV_PID"; fi
  if [ -n "${API_PID:-}" ]; then kill_baum "$API_PID"; fi
  wait 2>/dev/null
  for p in 5173 4173 5000; do port_belegt "$p" && fuser -k -n tcp "$p" >/dev/null 2>&1; done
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

run_script() {   # run_script <name> <base_url>
  local name="$1" base="$2"
  if [ -n "$FILTER" ] && [[ "$name" != *"$FILTER"* ]]; then return 0; fi
  echo ">> E2E: $name  (@ $base)"
  if APP_URL="$base" E2E_BASE_URL="$base" node "$FRONTEND/e2e/$name.mjs" >"$LOG_DIR/$name.log" 2>&1; then
    echo "   ✅ $name"; RESULTS+=("$name=0")
  else
    echo "   ❌ $name — Auszug:"; tail -8 "$LOG_DIR/$name.log" | sed 's/^/      /'
    RESULTS+=("$name=1")
  fi
}

start_server() {   # start_server <port> <cmd...> ; setzt SRV_PID und SRV_PORT
  SRV_PORT="$1"; shift
  # Der Port MUSS vor dem Start frei sein. Ist er es nicht, testet der Lauf sonst
  # gegen einen fremden Server und meldet ein Ergebnis, das nichts mit diesem Stand
  # zu tun hat. Lieber laut abbrechen.
  if ! warte_auf_freien_port "$SRV_PORT"; then
    echo "!! Port $SRV_PORT ist belegt und lässt sich nicht freimachen."
    echo "   Ein fremder Server würde die Ergebnisse verfälschen — Abbruch."
    exit 1
  fi
  # Z-32: je Profil ein EIGENES Log. Vorher schrieben Dev- und beide Preview-Server in
  # dieselbe Datei — der letzte gewann, und das Log des Dev-Servers (unter dem die meisten
  # Tests laufen) war am Ende des Laufs immer weg. Genau das hat die Suche nach dem
  # offline-browse-Fehlschlag unnötig verlängert.
  ( cd "$FRONTEND" && exec "$@" >"$LOG_DIR/server-$SRV_PORT.log" 2>&1 ) &
  SRV_PID=$!
}
stop_server() {
  [ -z "${SRV_PID:-}" ] && return 0
  kill_baum "$SRV_PID"
  wait "$SRV_PID" 2>/dev/null
  # Beweis statt Hoffnung: erst weitermachen, wenn der Port wirklich frei ist.
  if ! warte_auf_freien_port "${SRV_PORT:-0}"; then
    echo "!! Port ${SRV_PORT:-?} blieb nach dem Beenden belegt — Abbruch."
    exit 1
  fi
  SRV_PID=""; SRV_PORT=""
}

echo "== (1) Frische DB migrieren =="
psql -q -d postgres -c "DROP DATABASE IF EXISTS $DB WITH (FORCE)" >/dev/null
psql -q -d postgres -c "CREATE DATABASE $DB" >/dev/null
for f in "$REPO"/db/migrations/*.sql; do
  psql -q -d "$DB" -v ON_ERROR_STOP=1 -f "$f" >/dev/null \
    || { echo "!! Migration $(basename "$f") fehlgeschlagen"; exit 1; }
done
echo "   $(ls "$REPO"/db/migrations/*.sql | wc -l) Migrationen."

echo "== (2) API bauen + starten (:5000) =="
# Z-27: auch hier gilt — eine fremde API auf :5000 würde den ganzen Lauf verfälschen.
if ! warte_auf_freien_port 5000; then
  echo "!! Port 5000 ist belegt und lässt sich nicht freimachen — Abbruch."; exit 1
fi
dotnet build "$API_PROJ" -clp:ErrorsOnly >"$LOG_DIR/api-build.log" 2>&1 \
  || { echo "!! API-Build fehlgeschlagen"; tail -20 "$LOG_DIR/api-build.log"; exit 1; }
# Auth-Rate-Limit hochsetzen: die gesammelte Suite feuert viele Registrierungen/
# Logins von EINER Quell-IP (127.0.0.1) — mit den Prod-Defaults (30/min IP) liefe sie
# sonst in 429er. Nur für diese Test-Instanz, die Prod-Defaults bleiben unberührt.
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="http://localhost:5000" \
  Jobs__Enabled=false Mail__Host="" \
  RateLimiting__AuthIpPermitLimit=100000 RateLimiting__AuthEmailPermitLimit=100000 \
  dotnet run --project "$API_PROJ" --no-build --no-launch-profile >"$LOG_DIR/api.log" 2>&1 &
API_PID=$!
wait_for "http://localhost:5000/health" "API" 90 || { tail -40 "$LOG_DIR/api.log"; exit 1; }

echo "== (3) Profil A: Vite-Dev :5173 (real-Modus) =="
start_server 5173 env VITE_API_MODE=real "$FRONTEND/node_modules/.bin/vite" --port 5173 --strictPort
wait_for "http://localhost:5173/" "Vite-Dev" 60 || { tail -40 "$LOG_DIR/server-5173.log"; exit 1; }
for s in "${GROUP_DEV[@]}"; do run_script "$s" "http://localhost:5173"; done
stop_server

echo "== (4) Profil B: Vite-Preview :4173 (real-Build + Service Worker) =="
( cd "$FRONTEND" && VITE_API_MODE=real npm run build ) >"$LOG_DIR/build-real.log" 2>&1 \
  || { echo "!! Real-Build fehlgeschlagen"; tail -20 "$LOG_DIR/build-real.log"; exit 1; }
start_server 4173 "$FRONTEND/node_modules/.bin/vite" preview --port 4173 --strictPort
wait_for "http://localhost:4173/" "Vite-Preview(real)" 60 || { tail -40 "$LOG_DIR/server-4173.log"; exit 1; }
for s in "${GROUP_PREVIEW_REAL[@]}"; do run_script "$s" "http://localhost:4173"; done
stop_server

echo "== (5) Profil C: Vite-Preview :4173 (Mock-Build, axe-core) =="
( cd "$FRONTEND" && npm run build ) >"$LOG_DIR/build-mock.log" 2>&1 \
  || { echo "!! Mock-Build fehlgeschlagen"; tail -20 "$LOG_DIR/build-mock.log"; exit 1; }
start_server 4173 "$FRONTEND/node_modules/.bin/vite" preview --port 4173 --strictPort
wait_for "http://localhost:4173/" "Vite-Preview(mock)" 60 || { tail -40 "$LOG_DIR/server-4173.log"; exit 1; }
for s in "${GROUP_PREVIEW_MOCK[@]}"; do run_script "$s" "http://localhost:4173"; done
stop_server

echo ""
echo "======================== ZUSAMMENFASSUNG ========================"
FAIL=0
for r in "${RESULTS[@]}"; do
  name="${r%=*}"; code="${r#*=}"
  if [ "$code" = "0" ]; then printf "  ✅ %s\n" "$name"; else printf "  ❌ %s\n" "$name"; FAIL=1; fi
done
[ ${#RESULTS[@]} -eq 0 ] && echo "  (keine Skripte ausgeführt — FILTER=$FILTER?)"
echo "================================================================="
[ "$FAIL" = "0" ] && echo "GESAMT: GRÜN (${#RESULTS[@]} E2E)" || echo "GESAMT: ROT"
exit $FAIL
