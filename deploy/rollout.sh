#!/usr/bin/env bash
# Rollierender Deploy OHNE Ausfall — der Nutzer merkt von der Wartung nichts.
#
# Aufruf aus der Repo-Wurzel:
#   ./deploy/rollout.sh
#
# Was vorher passierte: `docker compose up -d --build` ersetzte den EINEN
# api-Container. Zwischen „alter Container gestoppt" und „neuer Container bereit"
# (Start, DB-Verbindung, Chromium-Prüfung — zusammen leicht 20-60 Sekunden) lief
# Caddy ins Leere, und JEDER Nutzer bekam 502. Genau das entfällt hier.
#
# Ablauf:
#   1. Neues Image bauen (noch schaltet nichts um — reine Bauzeit, kein Ausfall).
#   2. Migrationen einspielen. MÜSSEN rückwärtskompatibel sein, weil in Schritt 3
#      kurzzeitig ALTE und NEUE Programmversion gleichzeitig auf demselben Schema
#      arbeiten. Der CI-Wächter „migrations-kompatibel" erzwingt das.
#   3. Instanz BLAU ersetzen, warten bis sie wieder gesund ist — GRÜN bedient
#      die ganze Zeit weiter.
#   4. Dasselbe mit GRÜN — jetzt bedient BLAU (bereits neu) weiter.
#   5. Frontend/Proxy zuletzt (Caddy startet in Millisekunden neu und hält
#      bestehende Verbindungen).
#
# Bricht eine Instanz nicht sauber hoch, endet das Skript SOFORT mit Fehler und
# lässt die andere (alte, laufende) Instanz in Ruhe — der Betrieb läuft dann auf
# der alten Version weiter, statt halb umgestellt zu sein.
set -euo pipefail

cd "$(dirname "$0")/.."

# RELEASE-LOCK: Zwei gleichzeitige Rollouts wuerden die Instanzen ueberkreuz ersetzen
# und koennten am Ende BEIDE gleichzeitig neu starten — also genau der Ausfall, den das
# Skript verhindert. Ein zweiter Aufruf bricht deshalb sofort ab, statt zu warten.
exec 9>/tmp/wm-rollout.lock
if ! flock -n 9; then
    echo "✖ Es laeuft bereits ein Rollout (Sperre /tmp/wm-rollout.lock). Abgebrochen." >&2
    exit 1
fi

COMPOSE=(docker compose --env-file deploy/.env -f deploy/compose.prod.yml)

# Deployment-Identitaet (§15/§42): geht als WM_BUILD_SHA in die Container und ist
# danach ueber /api/version abfragbar — so ist BELEGBAR, welcher Stand bedient.
WM_BUILD_SHA="$(git rev-parse --short HEAD 2>/dev/null || echo unbekannt)"
export WM_BUILD_SHA
# Muss zur Startdauer der API passen (Dockerfile-HEALTHCHECK: start-period 30s,
# interval 15s, retries 5). 180s lässt auch einem langsamen Server Luft.
BEREIT_TIMEOUT="${WM_ROLLOUT_TIMEOUT:-180}"

info() { printf '\n\033[1m▶ %s\033[0m\n' "$1"; }
fehler() { printf '\n\033[31m✖ %s\033[0m\n' "$1" >&2; exit 1; }

# Wartet, bis der Container des Dienstes den Docker-Status "healthy" meldet
# (die HEALTHCHECK-Sonde ist /health/ready, prüft also auch die Datenbank).
warte_gesund() {
    local dienst="$1" ende=$(( SECONDS + BEREIT_TIMEOUT ))
    while (( SECONDS < ende )); do
        local cid status
        cid="$("${COMPOSE[@]}" ps -q "$dienst" 2>/dev/null || true)"
        if [ -n "$cid" ]; then
            status="$(docker inspect -f '{{.State.Health.Status}}' "$cid" 2>/dev/null || echo unbekannt)"
            [ "$status" = "healthy" ] && { printf '   %s ist bereit.\n' "$dienst"; return 0; }
            [ "$status" = "unhealthy" ] && {
                printf '   Logs von %s:\n' "$dienst" >&2
                "${COMPOSE[@]}" logs --tail 40 "$dienst" >&2 || true
                return 1
            }
        fi
        sleep 2
    done
    printf '   Logs von %s:\n' "$dienst" >&2
    "${COMPOSE[@]}" logs --tail 40 "$dienst" >&2 || true
    return 1
}

# Ersetzt EINE Instanz. --no-deps: nur diesen Dienst anfassen, sonst zöge Compose
# postgres/migrate mit hoch und der Vorteil wäre dahin.
ersetze() {
    local dienst="$1"
    info "Ersetze $dienst (die andere Instanz bedient weiter) …"
    "${COMPOSE[@]}" up -d --no-deps --force-recreate "$dienst"
    warte_gesund "$dienst" || fehler "$dienst wurde nicht bereit — Deployment abgebrochen. Die andere Instanz läuft unverändert weiter (alte Version im Betrieb)."
}

# --- 0. Vorbedingung: es müssen wirklich zwei Instanzen laufen ---------------
laufend=0
for d in api_blue api_green; do
    [ -n "$("${COMPOSE[@]}" ps -q "$d" 2>/dev/null || true)" ] && laufend=$(( laufend + 1 ))
done
if [ "$laufend" -lt 2 ]; then
    info "Es laufen noch nicht beide Instanzen — einmaliges vollständiges Hochfahren."
    "${COMPOSE[@]}" up -d --build
    warte_gesund api_blue  || fehler "api_blue wurde nicht bereit."
    warte_gesund api_green || fehler "api_green wurde nicht bereit."
    info "Fertig. Ab dem nächsten Mal läuft der Deploy ohne Ausfall."
    exit 0
fi

# --- 1. Bauen (noch ohne Umschaltung) ---------------------------------------
info "Baue neue Images …"
"${COMPOSE[@]}" build api_blue caddy

# --- 2. Migrationen ---------------------------------------------------------
# Läuft VOR dem Umschalten, weil gleich beide Programmversionen nebeneinander
# arbeiten. Deshalb sind nur rückwärtskompatible Schritte erlaubt (erweitern jetzt,
# aufräumen erst im nächsten Release) — CI erzwingt das.
info "Spiele Migrationen ein …"
"${COMPOSE[@]}" up --no-deps --exit-code-from migrate migrate \
    || fehler "Migration fehlgeschlagen — es wurde NICHTS umgeschaltet, der Betrieb läuft unverändert weiter."

# --- 3./4. Instanzen nacheinander ------------------------------------------
ersetze api_blue
ersetze api_green

# --- 5. Frontend/Proxy ------------------------------------------------------
info "Aktualisiere Frontend und Proxy …"
"${COMPOSE[@]}" up -d --no-deps caddy

# --- 6. NACHPRÜFUNG (§40) ---------------------------------------------------
# Ein Deployment gilt erst als gelungen, wenn der neue Stand nachweislich bedient.
# Ohne diese Prüfung hiesse "Skript fertig" nur, dass Container laufen — nicht, dass
# der richtige Code antwortet.
info "Prüfe nach, welcher Stand jetzt bedient …"
gesehen=""
for _ in $(seq 1 12); do
    antwort="$("${COMPOSE[@]}" exec -T caddy wget -qO- http://api:8080/api/version 2>/dev/null || true)"
    [ -z "$antwort" ] && { sleep 2; continue; }
    build="$(printf '%s' "$antwort" | sed -n 's/.*"build":"\([^"]*\)".*/\1/p')"
    case " $gesehen " in *" $build "*) ;; *) gesehen="$gesehen $build" ;; esac
    sleep 1
done
gesehen="$(echo "$gesehen" | tr -s ' ' | sed 's/^ //;s/ $//')"
if [ -z "$gesehen" ]; then
    fehler "Keine Antwort von /api/version — der neue Stand konnte NICHT bestaetigt werden."
fi
if [ "$gesehen" != "$WM_BUILD_SHA" ]; then
    fehler "Es antworten noch andere Staende ($gesehen), erwartet war nur $WM_BUILD_SHA. Bitte 'docker compose ps' pruefen."
fi
printf '   Beide Instanzen bedienen Stand %s.\n' "$WM_BUILD_SHA"

info "Deployment abgeschlossen — ohne Unterbrechung für die Nutzer (Stand $WM_BUILD_SHA)."
