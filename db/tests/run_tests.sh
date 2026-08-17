#!/usr/bin/env bash
# Spielt Migrationen in eine frische Test-DB ein und führt den RLS-Isolationstest
# als wm_app aus. Nutzt PGHOST/PGUSER/PGPASSWORD aus der Umgebung (CI) oder lokale Defaults.
set -euo pipefail
DB=wartungsmanager
SUPER=${PGUSER:-postgres}

psql -U "$SUPER" -d postgres -q -c "DROP DATABASE IF EXISTS $DB WITH (FORCE)"
psql -U "$SUPER" -d postgres -q -c "CREATE DATABASE $DB"
for f in "$(dirname "$0")"/../migrations/*.sql; do
  echo ">> Migration: $(basename "$f")"
  psql -U "$SUPER" -d "$DB" -q -v ON_ERROR_STOP=1 -f "$f"
done
echo ">> RLS-Isolationstest (als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/rls_isolation_test.sql"
echo ">> Notification-Dedup-Test (als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/notification_dedup_test.sql"
echo ">> Checklisten-Test (als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/checklist_test.sql"
echo ">> Person-Mapping-Test (CC-1, Migration 067, als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/person_mapping_test.sql"
echo ">> Protokoll-Freeze-Test (als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/protocol_freeze_test.sql"
echo ">> Auth-RLS-Test (als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/auth_rls_test.sql"
echo ">> Portal-Scope-Test (Migration 061, als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/portal_scope_test.sql"
echo ">> Techniker-Überlappungs-Test (Migration 017, als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/schedule_overlap_test.sql"
echo ">> Audit-Append-only-Test (Migration 018, als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/audit_append_only_test.sql"
echo ">> DSGVO-Anonymisierungs-Test (Migration 026, als wm_app)..."
PGPASSWORD=app_dev_pw psql -h "${PGHOST:-localhost}" -U wm_app -d "$DB" -v ON_ERROR_STOP=1 -f "$(dirname "$0")/gdpr_anonymize_test.sql"
echo ">> Protokoll-Race-Test (zwei parallele Sessions)..."
bash "$(dirname "$0")/protocol_race_test.sh"
