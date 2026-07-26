#!/bin/sh
# Startpunkt des API-Containers. Löst den Chromium-Pfad zur Laufzeit auf (die
# Browser-Build-Nummer im MCR-Playwright-Image kann sich zwischen Versionen
# ändern), sofern er nicht ohnehin per ENV/Config gesetzt ist, und startet dann
# die self-contained .NET-App.
set -eu

if [ -z "${Pdf__ChromiumPath:-}" ]; then
  # `set -e` greift in einer Pipeline nur auf den LETZTEN Befehl (head), und `ls` schreibt seinen
  # Fehler nach /dev/null — ein fehlender Browser blieb hier also unsichtbar. Deshalb wird der
  # Pfad unten ausdrücklich geprüft, statt sich auf den Exit-Code zu verlassen.
  Pdf__ChromiumPath="$(ls -d /ms-playwright/chromium-*/chrome-linux/chrome 2>/dev/null | head -1 || true)"
  export Pdf__ChromiumPath
fi

if [ -z "${Pdf__ChromiumPath:-}" ] || [ ! -x "${Pdf__ChromiumPath}" ]; then
  # Zweitprüfung Etappe 1 (Z-14): Das war nur eine WARN-Zeile — der Container startete, der
  # Healthcheck prüft ausschließlich /health/ready (Datenbank), und das Deployment war grün.
  # Kaputt war es trotzdem: JEDES Dokument dieses Produkts hängt am Renderer (Angebot, Rechnung,
  # Wartungsprotokoll, Mahnung mit Anhang, DSGVO-Auskunft). Der Betrieb hätte es erst gemerkt,
  # als jemand ein PDF braucht — im Kundengespräch.
  # Das Image BRINGT Chromium mit; ist der Pfad nicht auflösbar, ist das Image bzw. die
  # Konfiguration defekt und keine Laufzeitschwankung. Also lauter Startabbruch statt stiller
  # Teilfunktion. Ein abweichender Pfad lässt sich per Pdf__ChromiumPath vorgeben.
  echo "❌ Kein ausführbares Chromium gefunden (gesucht: /ms-playwright/chromium-*/chrome-linux/chrome," >&2
  echo "   vorgegeben: '${Pdf__ChromiumPath:-<leer>}')." >&2
  echo "   Ohne Browser kann die API kein einziges PDF erzeugen — Angebote, Rechnungen," >&2
  echo "   Wartungsprotokolle, Mahnungen und DSGVO-Auskünfte wären betroffen." >&2
  echo "   Image prüfen oder Pdf__ChromiumPath auf einen vorhandenen Browser setzen." >&2
  exit 1
fi

exec /app/Wm.Api
