#!/usr/bin/env bash
# dev-down.sh — Gegenstück zu dev-up.sh: stoppt die lokalen Dev-Prozesse.
#
# Beendet die von dev-up.sh gestarteten Hintergrundprozesse (API, Frontend)
# anhand der PID-Dateien unter .dev/ und stoppt die docker-compose-Dienste.
# Die Daten (pgdata-Volume) bleiben erhalten.
#
# Flags:
#   --all   zusätzlich `docker compose down` (Container entfernen; Volume bleibt)
#   -h      Hilfe
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$REPO_ROOT"
DEV_DIR="$REPO_ROOT/.dev"

DOWN_ALL=0
case "${1:-}" in
  --all) DOWN_ALL=1 ;;
  -h|--help) sed -n '2,12p' "$0"; exit 0 ;;
  "") ;;
  *) echo "Unbekanntes Flag: $1"; exit 2 ;;
esac

say() { printf '\033[1;36m>> %s\033[0m\n' "$*"; }

stop_pid() {  # stop_pid <name> <pidfile>
  local name="$1" pidf="$2" pid i
  if [ -f "$pidf" ]; then
    pid="$(cat "$pidf")"
    if kill -0 "$pid" 2>/dev/null; then
      say "Stoppe $name (PID $pid) …"
      # dev-up.sh startete den Prozess per setsid als Gruppenleiter (PGID==PID) —
      # die ganze Gruppe beenden (npm/vite/esbuild bzw. dotnet/Kestrel).
      kill -TERM -- -"$pid" 2>/dev/null || kill -TERM "$pid" 2>/dev/null || true
      for i in 1 2 3 4 5 6; do kill -0 "$pid" 2>/dev/null || break; sleep 0.5; done
      kill -KILL -- -"$pid" 2>/dev/null || true
    fi
    rm -f "$pidf"
  fi
}

stop_pid "Frontend" "$DEV_DIR/frontend.pid"
stop_pid "API"      "$DEV_DIR/api.pid"

if command -v docker >/dev/null 2>&1 && docker compose ps -q 2>/dev/null | grep -q .; then
  if [ "$DOWN_ALL" = 1 ]; then
    say "docker compose down (Volume bleibt) …"
    docker compose down
  else
    say "Stoppe docker-compose-Dienste (Daten bleiben) …"
    docker compose stop
  fi
fi

say "Dev-Umgebung gestoppt."
