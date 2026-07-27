#!/usr/bin/env bash
# D4 — Preflight: prüft deploy/.env VOR `docker compose up`. Fängt die klassischen
# Go-Live-Stolperer (vergessenes/Platzhalter-Secret, fehlende Domain, ACME-Mail)
# ab, bevor die Container hochfahren und kryptisch scheitern. Gibt NIE Secret-
# Werte aus, nur Namen + Länge. Exit 0 = grün, Exit 1 = rot (mit Diagnose).
#
# Lauf:  bash deploy/preflight.sh            (nutzt deploy/.env)
#        bash deploy/preflight.sh pfad/zur/.env
set -euo pipefail

ENV_FILE="${1:-$(dirname "$0")/.env}"
fail=0
note() { echo "  ✗ $1"; fail=1; }
ok()   { echo "  ✓ $1"; }

if [ ! -f "$ENV_FILE" ]; then
  echo "❌ $ENV_FILE fehlt — kopiere deploy/.env.example nach deploy/.env und setze Werte."
  exit 1
fi
echo "▶ Preflight: $ENV_FILE"

# Wert einer Variablen lesen, ohne ihn je auszugeben (|| true gegen pipefail).
get() { { grep -E "^$1=" "$ENV_FILE" || true; } | tail -1 | cut -d= -f2-; }

check_pw() {   # name
  local v; v="$(get "$1")"
  if   [ -z "$v" ];                            then note "$1 fehlt/leer"
  elif printf '%s' "$v" | grep -q 'CHANGEME';  then note "$1 ist noch der Platzhalter (CHANGEME)"
  else ok "$1 gesetzt"; fi
}
check_secret() {   # name minlen
  local v; v="$(get "$1")"
  if   [ -z "$v" ];                            then note "$1 fehlt/leer"
  elif printf '%s' "$v" | grep -q 'CHANGEME';  then note "$1 ist noch der Platzhalter (CHANGEME)"
  elif [ "${#v}" -lt "$2" ];                   then note "$1 zu kurz (${#v} < $2 Zeichen)"
  else ok "$1 gesetzt (${#v} Zeichen)"; fi
}

# --- Datenbank-Rollen ---
check_pw POSTGRES_SUPERUSER_PASSWORD
check_pw WM_APP_PASSWORD
check_pw WM_MIGRATOR_PASSWORD

# --- Auth-/Feed-Geheimnisse (HS256/HMAC, >= 32 Zeichen) ---
check_secret WM_JWT_SECRET 32
check_secret WM_FEED_SECRET 32

# --- Domain / TLS ---
DOMAIN="$(get WM_DOMAIN)"
if   [ -z "$DOMAIN" ];                     then note "WM_DOMAIN fehlt"
elif [ "$DOMAIN" = "wartung.example.de" ]; then note "WM_DOMAIN ist noch der Beispielwert"
else ok "WM_DOMAIN=$DOMAIN"; fi

# ACME-Mail nur bei echtem TLS nötig (Domain, die nicht mit ':' beginnt, z. B. :80).
case "$DOMAIN" in
  :*) ok "WM_DOMAIN ohne TLS ($DOMAIN) — ACME-Mail nicht nötig" ;;
  *)  EMAIL="$(get WM_ACME_EMAIL)"
      if [ -z "$EMAIL" ] || [ "$EMAIL" = "admin@example.de" ]; then
        note "WM_ACME_EMAIL fehlt/Beispiel (für Let's-Encrypt-Zertifikat nötig)"
      else ok "WM_ACME_EMAIL gesetzt"; fi ;;
esac

# --- Mail: PFLICHT (Zweitprüfung Z-02). Früher stand hier „ohne Host ⇒ Logging-Fallback, das ist
# erlaubt" — und genau das war der Defekt: der Fallback schreibt die Mail ins Log und meldet Erfolg.
# Die Mahnung eskalierte die Stufe, buchte die MAHNGEBÜHR und protokollierte „verschickt an kunde@…"
# für ein Schreiben, das nie existierte. Die API bricht seit Etappe 1 ohne Mail:Host den Start ab
# (außerhalb der Entwicklung), also muss der Preflight das ROT melden statt grün. ---
MAIL_HOST="$(get WM_MAIL_HOST)"
MAIL_FROM="$(get WM_MAIL_FROM)"
case "$MAIL_HOST" in
  ""|*CHANGEME*)
    note "WM_MAIL_HOST fehlt/Platzhalter — die API startet ohne SMTP-Server nicht (sonst würde jede Mahnung nur ins Log geschrieben, aber als verschickt samt Gebühr verbucht)" ;;
  *)
    # Absender muss gesetzt UND real sein: der Beispielwert wartung@example.de gehört niemandem,
    # jeder seriöse Relay lehnt ihn ab oder markiert ihn als Spam — und zwar erst zur Versandzeit.
    case "$MAIL_FROM" in
      ""|*CHANGEME*|wartung@example.de)
        note "WM_MAIL_FROM fehlt/Platzhalter — ohne gültige, dir gehörende Absenderadresse lehnt der Mailserver den Versand ab" ;;
      *)
        ok "Mail-Versand konfiguriert (Host + Absender gesetzt)" ;;
    esac ;;
esac

echo
if [ "$fail" -ne 0 ]; then
  echo "❌ Preflight ROT — deploy/.env korrigieren, dann erneut."
  exit 1
fi
echo "✅ Preflight GRÜN — deploy/.env ist vollständig."
echo "   Weiter:  docker compose -f deploy/compose.prod.yml up -d --build"
