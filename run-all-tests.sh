#!/usr/bin/env bash
# Top-Level-Regressionslauf: ALLE Testebenen in EINEM Kommando, mit einer
# Gesamt-Übersicht am Ende. Reihenfolge ist bewusst seriell — SQL-Suite,
# .NET-Integration und der E2E-Runner legen JEWEILS die Datenbank 'wartungsmanager'
# frisch an (DROP+CREATE), dürfen sich also nicht überlappen.
#
# Ebenen:
#   1) SQL-Suite            db/tests/run_tests.sh   (RLS/Freeze/Dedup/DSGVO … als wm_app)
#   2) .NET-Integration     Wm.IntegrationTests     (API+EF gegen echte DB)
#   3) .NET-Unit            Wm.Tests                (reine Domänenlogik)
#   4) Frontend-Typecheck   tsc -b
#   5) Vitest               Frontend-Unit/Contract
#   6) Gesammelte E2E       frontend/e2e/run-all-e2e.sh  (Browser, 3 Server-Profile)
#
# Nutzung:  bash run-all-tests.sh
#   SKIP_E2E=1   überspringt die (langsame) Browser-E2E-Suite für schnelle Läufe.
set -uo pipefail

REPO="$(cd "$(dirname "$0")" && pwd)"
export PGHOST="${PGHOST:-localhost}"
export PGPORT="${PGPORT:-5432}"
export PGUSER="${PGUSER:-postgres}"
export PGPASSWORD="${PGPASSWORD:-postgres}"
export PATH="/opt/node22/bin:$PATH"
export NODE_PATH="${NODE_PATH:-/opt/node22/lib/node_modules}"

declare -a NAMES RESULTS
run() {   # run <name> <cmd...>
  local name="$1"; shift
  echo ""; echo "════════════════════════════════════════════════════════════"
  echo ">> $name"
  echo "════════════════════════════════════════════════════════════"
  if "$@"; then NAMES+=("$name"); RESULTS+=(0); echo "   ✅ $name"
  else NAMES+=("$name"); RESULTS+=(1); echo "   ❌ $name"; fi
}

sql_suite()   { bash "$REPO/db/tests/run_tests.sh"; }
integration() { dotnet test "$REPO/backend/tests/Wm.IntegrationTests/Wm.IntegrationTests.csproj" --nologo; }
unit()        { dotnet run --project "$REPO/backend/tests/Wm.Tests/Wm.Tests.csproj"; }
typecheck()   { ( cd "$REPO/frontend" && npx tsc -b ); }
vitest()      { ( cd "$REPO/frontend" && npx vitest run ); }
e2e()         { bash "$REPO/frontend/e2e/run-all-e2e.sh"; }

run "SQL-Suite"          sql_suite
run ".NET-Integration"   integration
run ".NET-Unit"          unit
run "Frontend-Typecheck" typecheck
run "Vitest"             vitest
if [ "${SKIP_E2E:-0}" = "1" ]; then
  echo ""; echo ">> Gesammelte E2E übersprungen (SKIP_E2E=1)."
else
  run "Gesammelte E2E"   e2e
fi

echo ""
echo "════════════════════ GESAMT-ÜBERSICHT ════════════════════"
FAIL=0
for i in "${!NAMES[@]}"; do
  if [ "${RESULTS[$i]}" = "0" ]; then printf "  ✅ %s\n" "${NAMES[$i]}"
  else printf "  ❌ %s\n" "${NAMES[$i]}"; FAIL=1; fi
done
echo "═══════════════════════════════════════════════════════════"
[ "$FAIL" = "0" ] && echo "GESAMT: GRÜN — alle Testebenen bestanden." || echo "GESAMT: ROT"
exit $FAIL
