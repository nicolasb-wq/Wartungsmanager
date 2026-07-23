@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

echo Stoppe Wartungsmanager ...
docker compose -f deploy\compose.local.yml down
echo.
echo Gestoppt. Deine Daten (Kunden, Wartungen, Fotos) bleiben erhalten.
echo Zum erneuten Start: "Wartungsmanager-starten.bat" doppelklicken.
echo.
pause
