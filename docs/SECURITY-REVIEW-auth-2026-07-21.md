# Security-Review — App-Auth-Fluss (Stufe 2.1/2.2, 2026-07-21)

Umfang: der in Stufe 1.1–2.2 geänderte Auth-Fluss — Body-Transport (ADR-0018),
sichere native Token-Ablage, Offline-Boot, API-Versionierung/Gate. Adversarial
gelesen: `AuthEndpoints.cs`, `AuthService.cs`, `httpApis.ts` (createBodyAuth),
`refreshStore.ts`, `platform.ts`, `Program.cs` (Middleware/CORS/Rate-Limit).
Kein Anspruch auf Vollständigkeit; ich bin kein zertifizierter Auditor — vor
Produktivbetrieb der App ist ein externer Pen-Test empfehlenswert.

## Behobene Befunde

### 1. (Funktional + sicherheitsrelevant) Cross-Origin ohne CORS — App käme nicht durch
Der native WebView lädt von `https://localhost`, die API liegt auf einem absoluten
Host ⇒ jeder API-Aufruf ist cross-origin. Es war **kein CORS** konfiguriert; die
App-Requests würden von der WebView-Engine blockiert. **Fix:** eng gefasste
CORS-Policy für die festen Capacitor-Herkünfte (`https://localhost`,
`capacitor://localhost`), **ohne `AllowCredentials`** (die App nutzt Bearer +
Body-Refresh, keine Cookies). Damit wird der Cookie-Weg des Browsers **nicht**
geöffnet, und eine fremde Herkunft bekommt kein `Access-Control-Allow-Origin`.
Bewiesen: 2 Integrationstests (`CorsTests`). Alternative (native HTTP via
`CapacitorHttp`) im Runbook erwähnt, aber hier nicht gewählt, weil server-seitiges
CORS testbar ist und die fetch/Blob-Semantik unverändert lässt.

### 2. (Härtung) Wächter erzwang nur „absolut", nicht „TLS"
`nativeApiBaseWarning` warnte bei relativer Basis, aber nicht bei `http://` — ein
Klartext-`VITE_API_BASE` hätte den (im App-Body reisenden) Refresh-Token abhörbar
gemacht. **Fix:** der Wächter meldet jetzt auch Klartext-`http://`. Bewiesen: +1
Unit-Test.

## Geprüft & in Ordnung (keine Änderung)
- **XSS-Exfiltration geschlossen:** Auf dem App-Weg liest der Server den Refresh-
  Token **nur aus dem Body, nie aus dem Cookie**; der HttpOnly-Cookie wird nie in
  eine JS-lesbare Antwort gespiegelt (Integrationstest „Browser leakt nie").
- **CSRF:** Cookie-Refresh ist same-origin + `SameSite=Strict`; ohne CORS-Credentials
  keine cross-site-Cookie-Sitzung.
- **Rotation/Diebstahl-Erkennung (ADR-0007):** transport-unabhängig im `AuthService`;
  der App-Weg erbt sie 1:1 (Integrationstest: rotierter Token ⇒ 401 + Revoke-all).
- **Brute-Force:** Rate-Limit „auth" (10/min pro echter Client-IP via
  `UseForwardedHeaders`) gilt für die gesamte `/api/v1/auth`-Gruppe, inkl. der neuen
  Body-Endpoints.
- **Kein Token-Logging** in Auth-Pfaden.

## Akzeptierte Rest-Risiken (bewusst, dokumentiert)
- **Access-Token in sicherer Ablage:** Für den Offline-Boot liegt auch der (kurz-
  lebige) Access-Token im Keychain/Keystore. Bewertung: geringes Risiko (OS-Secure-
  Storage, kurze Lebensdauer). Belegt in ADR-0018.
- **On-Device unbewiesen:** Die tatsächliche Keystore-Verschlüsselung ist ohne Gerät
  hier nicht verifizierbar (Runbook Stufe 2.3, Emulator/Gerät).
- **Rate-Limit pro IP:** Mobilfunk-/CGNAT-geteilte IPs könnten mehrere legitime
  Nutzer gemeinsam limitieren — Ops-Nuance, kein Sicherheitsloch. Bei Bedarf später
  auf einen feineren Partitionsschlüssel umstellen.
