@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

echo ============================================================
echo    Wartungsmanager wird gestartet
echo ============================================================
echo.

REM --- 1) Laeuft Docker Desktop? ---------------------------------------------
docker version >nul 2>&1
if errorlevel 1 (
  echo [!] Docker Desktop laeuft nicht oder ist noch nicht installiert.
  echo.
  echo     1^) Docker Desktop installieren:
  echo        https://www.docker.com/products/docker-desktop/
  echo     2^) Docker Desktop starten und warten, bis das Wal-Symbol
  echo        unten rechts GRUEN/ruhig ist.
  echo     3^) Diese Datei erneut doppelklicken.
  echo.
  pause
  exit /b 1
)

echo Baue und starte die Anwendung ...
echo (Beim allerersten Mal dauert das einige Minuten - bitte Geduld.)
echo.
docker compose -f deploy\compose.local.yml up -d --build
if errorlevel 1 (
  echo.
  echo [!] Der Start ist fehlgeschlagen. Bitte die Meldungen oben pruefen
  echo     und im Zweifel den Text an die Entwicklung weitergeben.
  echo.
  pause
  exit /b 1
)

echo.
echo Warte, bis die Weboberflaeche bereit ist ...
set /a tries=0
:waitloop
curl -s -o nul http://localhost:8080/ >nul 2>&1
if not errorlevel 1 goto ready
set /a tries+=1
if %tries% geq 60 goto slowstart
timeout /t 2 >nul
goto waitloop

:ready
echo.
echo ============================================================
echo    Fertig! Die App laeuft unter:   http://localhost:8080
echo ============================================================
echo.
echo Der Browser wird jetzt geoeffnet. Zum Stoppen spaeter
echo "Wartungsmanager-stoppen.bat" doppelklicken.
echo.
start "" http://localhost:8080
pause
exit /b 0

:slowstart
echo.
echo Die App braucht noch einen Moment. Oeffne in ein paar Minuten
echo einfach selbst im Browser:   http://localhost:8080
echo.
start "" http://localhost:8080
pause
exit /b 0
