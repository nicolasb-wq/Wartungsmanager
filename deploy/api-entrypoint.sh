#!/bin/sh
# Startpunkt des API-Containers. Löst den Chromium-Pfad zur Laufzeit auf (die
# Browser-Build-Nummer im MCR-Playwright-Image kann sich zwischen Versionen
# ändern), sofern er nicht ohnehin per ENV/Config gesetzt ist, und startet dann
# die self-contained .NET-App.
set -e

if [ -z "${Pdf__ChromiumPath:-}" ]; then
  Pdf__ChromiumPath="$(ls -d /ms-playwright/chromium-*/chrome-linux/chrome 2>/dev/null | head -1)"
  export Pdf__ChromiumPath
fi

if [ -z "${Pdf__ChromiumPath:-}" ] || [ ! -x "${Pdf__ChromiumPath}" ]; then
  echo "WARN: Kein Chromium unter /ms-playwright/chromium-*/chrome-linux/chrome gefunden — PDF-Rendering wird fehlschlagen." >&2
fi

exec /app/Wm.Api
