#!/usr/bin/env bash
# D3 — pg_dump-Backups mit Rotation. Modi:
#   backup.sh once         — ein einzelnes logisches Dump (für Cron/manuell)
#   backup.sh basebackup   — ein physisches Basis-Backup (PITR-Anker) + WAL-Cleanup
#   backup.sh loop         — täglich ~03:30 dumpen, sonntags zusätzlich Basis-Backup
#
# Zwei Sicherungsebenen (siehe docs/DISASTER-RECOVERY.md):
#   1) Logisches Dump (pg_dump .sql.gz) — einfacher, inspizierbarer Voll-Restore.
#   2) PITR: physisches Basis-Backup (pg_basebackup) + fortlaufend archivierte WAL
#      (archive_command im postgres-Dienst) ⇒ Wiederherstellung auf einen BELIEBIGEN
#      Zeitpunkt, Datenverlustfenster nahe 0 statt „letzter Nacht-Dump".
#
# Erwartete Umgebung: PGHOST PGUSER PGPASSWORD PGDATABASE, BACKUP_KEEP_DAYS.
# Ziel Dumps: /backups (persistentes Volume). Ziel PITR: /wal_archive (dasselbe
# Volume, das der postgres-Dienst per archive_command füllt). Beides per rclone/S3
# off-site spiegeln (offsite-sync.sh).
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-/backups}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
WAL_ARCHIVE="${WAL_ARCHIVE:-/wal_archive}"   # vom postgres-Dienst gefüllt (archive_command)
BASE_DIR="${BASE_DIR:-$WAL_ARCHIVE/base}"     # physische Basis-Backups (PITR-Anker)
# Verschlüsselung-at-rest (optional): Ist eine age-Empfängerdatei gesetzt, werden
# Dumps und Basis-Backups mit age (Public-Key/Empfänger-Modus) verschlüsselt. Auf
# dem Server liegt NUR der öffentliche Empfänger — entschlüsseln kann nur, wer die
# OFFLINE verwahrte private Identität hat (selbst ein kompromittierter Server nicht).
# ⚠️ Geht die private Identität verloren, sind die Backups UNWIDERRUFLICH unlesbar.
AGE_RECIPIENTS_FILE="${BACKUP_AGE_RECIPIENTS_FILE:-}"
mkdir -p "$BACKUP_DIR"

# Verschlüsselt $1 zu $1.age (und löscht das Klartext-Original), FALLS eine
# Empfängerdatei konfiguriert ist. Gibt den effektiven Dateinamen aus. Ohne
# Konfiguration bleibt alles wie bisher (Klartext) — abwärtskompatibel.
maybe_encrypt() {
  local f="$1"
  [ -n "$AGE_RECIPIENTS_FILE" ] || { echo "$f"; return 0; }
  command -v age >/dev/null 2>&1 || { echo "!! age nicht gefunden, aber Verschlüsselung verlangt — Abbruch." >&2; return 1; }
  if age -R "$AGE_RECIPIENTS_FILE" -o "$f.age" "$f"; then
    rm -f "$f"
    echo "$f.age"
  else
    rm -f "$f.age"
    echo "!! age-Verschlüsselung fehlgeschlagen für $f." >&2
    return 1
  fi
}

# Z-09: Verschlüsselt die NOCH NICHT final benannte Datei ($1 = *.partial) und gibt den neuen
# .partial-Namen aus, dessen Endung dem Zielnamen ($2) entspricht. So trägt die fertige Datei
# ihren endgültigen Namen erst, wenn sie wirklich fertig ist — bei einem Fehler existiert kein
# Klartext-Dump unter einem Namen, den restore.sh oder der Off-Site-Spiegel akzeptieren würden.
# Ohne konfigurierte Empfängerdatei bleibt alles wie bisher (Klartext, abwärtskompatibel).
maybe_encrypt_partial() {
  local tmp="$1" ziel="$2"
  [ -n "$AGE_RECIPIENTS_FILE" ] || { echo "$tmp"; return 0; }
  command -v age >/dev/null 2>&1 || { echo "!! age nicht gefunden, aber Verschlüsselung verlangt — Abbruch." >&2; return 1; }
  local out="$ziel.age.partial"
  if age -R "$AGE_RECIPIENTS_FILE" -o "$out" "$tmp"; then
    rm -f "$tmp"
    echo "$out"
  else
    rm -f "$out"
    echo "!! age-Verschlüsselung fehlgeschlagen — KEIN Backup geschrieben (auch kein Klartext)." >&2
    return 1
  fi
}

dump_once() {
  local ts file tmp
  ts="$(date +%Y%m%d-%H%M%S)"
  file="$BACKUP_DIR/wartungsmanager-$ts.sql.gz"
  tmp="$file.partial"
  echo ">> pg_dump -> $file"
  # -Fc wäre kompakter, aber .sql.gz ist ohne Tools inspizierbar/wiederherstellbar.
  # ATOMAR: erst in *.partial schreiben, nur bei Erfolg auf den finalen Namen
  # umbenennen. Sonst hinterlässt ein fehlgeschlagenes pg_dump (DB weg, Platte
  # voll, …) eine abgeschnittene .sql.gz, die restore.sh/offsite später für ein
  # gültiges Backup halten würden. pipefail lässt den if-Zweig sauber greifen.
  if pg_dump --no-owner --clean --if-exists "$PGDATABASE" | gzip -9 > "$tmp"; then
    # Zweitprüfung Etappe 1 (Z-09) — REIHENFOLGE: erst verschlüsseln, DANN final benennen.
    # Vorher lief das umgekehrt: der Klartext-Dump wurde sofort auf den endgültigen Namen
    # umbenannt und erst danach verschlüsselt. Scheiterte die Verschlüsselung (age-Binary fehlt,
    # oder Docker legt für den Bind-Mount deploy/age/recipients.txt stillschweigend ein LEERES
    # VERZEICHNIS an — der realistische Auslöser), blieb der vollständige Klartext-Dump der
    # Kundendatenbank liegen: restore.sh 'latest' findet ihn, und der Off-Site-Spiegel hätte ihn
    # in den Bucket geschoben. Genau das, was die Verschlüsselung verhindern soll.
    # Jetzt existiert der finale Name erst, wenn der Inhalt seine endgültige Form hat.
    # ACHTUNG (vom Drill-Schritt 4b gefunden): NICHT direkt in $tmp zuweisen. Bei einem Fehlschlag
    # liefert die Kommandosubstitution einen LEEREN String — ein anschließendes `rm -f "$tmp"` würde
    # dann nichts löschen und die Klartext-*.partial läge weiter auf der Platte. Der Ursprungsname
    # muss also erhalten bleiben, bis das Aufräumen erledigt ist.
    local fertig
    if ! fertig="$(maybe_encrypt_partial "$tmp" "$file")"; then
      rm -f "$tmp"
      return 1
    fi
    file="${fertig%.partial}"
    mv "$fertig" "$file"
    echo ">> fertig ($(du -h "$file" | cut -f1))"
  else
    rm -f "$tmp"
    echo "!! pg_dump fehlgeschlagen — KEIN Backup geschrieben ($file)." >&2
    return 1
  fi
  # Rotation: alles älter als KEEP_DAYS löschen (Klartext .sql.gz UND .sql.gz.age;
  # nie *.partial).
  find "$BACKUP_DIR" -name 'wartungsmanager-*.sql.gz' -type f -mtime "+$KEEP_DAYS" -print -delete
  find "$BACKUP_DIR" -name 'wartungsmanager-*.sql.gz.age' -type f -mtime "+$KEEP_DAYS" -print -delete
}

# --- PITR: physisches Basis-Backup + WAL-Aufräumung ---------------------------
basebackup_once() {
  mkdir -p "$BASE_DIR"
  local ts dir startwal
  ts="$(date +%Y%m%d-%H%M%S)"
  dir="$BASE_DIR/base-$ts"
  # Konservative Untergrenze der noch benötigten WAL: das Segment VOR dem Backup-
  # Start. So räumen wir später nie WAL weg, das ein behaltenes Basis-Backup zum
  # Anfahren noch braucht (lieber etwas zu viel behalten als zu wenig).
  startwal="$(psql -tArc "SELECT pg_walfile_name(pg_current_wal_lsn())")"
  echo ">> pg_basebackup -> $dir (Start-WAL $startwal)"
  # -Ft -z: komprimierte tar-Bälle; -Xfetch: nötige WAL landen in base.tar.gz, das
  # Backup ist damit für sich konsistent. Atomar über *.partial.
  if pg_basebackup -D "$dir.partial" -Ft -z -Xfetch -w; then
    mv "$dir.partial" "$dir"
    # Optional: die tar-Bälle im Anker verschlüsseln (.tar.gz → .tar.gz.age). Die
    # .startwal-Marke (nur ein WAL-Dateiname, kein Inhalt) bleibt Klartext fürs Pruning.
    if [ -n "$AGE_RECIPIENTS_FILE" ]; then
      local t
      for t in "$dir"/*.tar.gz; do [ -e "$t" ] && { maybe_encrypt "$t" >/dev/null || return 1; }; done
    fi
    echo "$startwal" > "$BASE_DIR/base-$ts.startwal"
    echo ">> fertig ($(du -sh "$dir" | cut -f1))"
  else
    rm -rf "$dir.partial"
    echo "!! pg_basebackup fehlgeschlagen — KEIN Basis-Backup geschrieben." >&2
    return 1
  fi
  prune_pitr
}

prune_pitr() {
  # Basis-Backups (+ ihre Startmarken) wie die Dumps rotieren.
  find "$BASE_DIR" -maxdepth 1 -name 'base-*' -mtime "+$KEEP_DAYS" -print -exec rm -rf {} +
  # WAL bis zum ÄLTESTEN noch behaltenen Basis-Backup wegräumen. pg_archivecleanup
  # entfernt in $WAL_ARCHIVE nur Segmente ÄLTER als der Startmarker — Basis-Backups
  # im base/-Unterordner und Nicht-WAL-Dateien bleiben unangetastet.
  local oldest cutoff
  oldest="$(ls -1 "$BASE_DIR"/base-*.startwal 2>/dev/null | sort | head -1)"
  if [ -n "$oldest" ] && [ -d "$WAL_ARCHIVE" ]; then
    cutoff="$(cat "$oldest")"
    echo ">> pg_archivecleanup $WAL_ARCHIVE $cutoff (ältere WAL entfernen)"
    pg_archivecleanup "$WAL_ARCHIVE" "$cutoff" || echo "!! WAL-Cleanup übersprungen."
  fi
}

case "${1:-once}" in
  once) dump_once ;;
  basebackup) basebackup_once ;;
  loop)
    echo ">> Backup-Dienst gestartet (täglich Dump, sonntags Basis-Backup, Aufbewahrung ${KEEP_DAYS} Tage)."
    while true; do
      # Bis zum nächsten 03:30 schlafen, dann dumpen.
      now=$(date +%s)
      next=$(date -d 'tomorrow 03:30' +%s 2>/dev/null || echo $((now + 86400)))
      sleep $(( next - now ))
      # Zweitprüfung Etappe 1 (Z-11): Der Fehlerpfad war eine Logzeile, und der Dienst läuft weiter.
      # Mit `restart: unless-stopped` und OHNE Healthcheck sah der Betreiber monatelang
      # „backup   Up 3 months" — grün. Nach BACKUP_KEEP_DAYS hatte die Rotation zusätzlich die
      # letzten GUTEN Dumps entfernt: dann existierte kein Backup mehr, und nichts hat es gemeldet.
      # Jetzt schreibt jeder erfolgreiche Dump einen Zeitstempel; der Healthcheck in
      # compose.prod.yml schlägt Alarm, sobald dieser Marker zu alt ist.
      if dump_once; then
        date +%s > "$BACKUP_DIR/.last-success"
      else
        echo "!! Dump fehlgeschlagen — nächster Versuch morgen. Der Healthcheck wird rot, sobald" \
             "der letzte Erfolg älter als 36 Stunden ist."
      fi
      # Sonntags zusätzlich ein PITR-Basis-Backup ziehen (Anker + WAL-Rotation).
      # Zwischen zwei Ankern hält das WAL-Archiv (bis KEEP_DAYS) die Lücke.
      if [ "$(date +%u)" = "7" ]; then
        basebackup_once || echo "!! Basis-Backup fehlgeschlagen — WAL bleiben, Anker fehlt bis nächste Woche."
      fi
    done
    ;;
  *) echo "Aufruf: backup.sh [once|basebackup|loop]"; exit 2 ;;
esac

# Zurückspielen: siehe deploy/restore.sh (Gegenstück). Rollen müssen vorher
# existieren (migrate-Dienst) — pg_dump sichert GRANTs/RLS, nicht die Rollen.
#
# Off-Site (empfohlen, außerhalb dieses Skripts): das /backups-Volume regelmäßig
# auf Object Storage spiegeln, z. B.  rclone sync /backups remote:wm-backups
# — ein Hetzner-Ausfall darf nicht Daten UND Backup gleichzeitig treffen.
