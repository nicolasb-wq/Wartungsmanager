# Android-Release-Runbook (Wartungsmanager, Capacitor)

Stand: 2026-07-21 (Multi-Plattform Stufe 2.3) · Bezug: ADR-0017 (Capacitor-Hülle),
ADR-0018 (App-Auth-Transport). Dieses Runbook läuft auf **deiner Entwickler-Maschine**
mit Android Studio — nicht im CI-Container (der hat kein Android SDK).

> Konventionen: `SERVER` = deine öffentliche API-Domain (HTTPS), z. B.
> `wartung.example.de`. Befehle laufen im Ordner `frontend/`, wenn nicht anders
> gesagt. „prüfbedürftig" heißt: gegen die aktuelle offizielle Doku prüfen, weil
> sich Details (SDK-Versionen, Play-Regeln, Gebühren) ändern.

---

## ⚠️ ZUERST LESEN: Der Signing-Key ist unwiderruflich

Eine Android-App wird mit einem **Signing-Key** signiert. Google akzeptiert ein
Update nur, wenn es mit **demselben Key** signiert ist wie die erste Version.

- **Verlierst du den selbstverwalteten App-Signing-Key** (und nutzt **kein** Play
  App Signing), ist das **UNWIDERRUFLICH**: Du kannst dieselbe App **nie wieder
  aktualisieren**. Der einzige Ausweg ist eine **komplett neue App** mit neuem
  Package-Namen (`de.wartungsmanager.app` → etwas Neues) — alle Nutzer, Bewertungen
  und Installationen sind weg.
- **Deshalb: Play App Signing aktivieren** (Standard bei neuen Apps). Dann verwahrt
  **Google** den App-Signing-Key sicher. Du signierst nur noch mit einem **Upload-
  Key**; geht der verloren, kannst du ihn **zurücksetzen** (neuen Key erzeugen,
  Zertifikat hochladen, Reset beantragen — Dauer laut Google Minuten bis 1–2
  Werktage, *prüfbedürftig*). Die Nutzer merken davon nichts.

**Bewahre Keystore-Datei UND Passwörter an zwei getrennten, gesicherten Orten auf
(z. B. Passwort-Manager + verschlüsseltes Backup). Committe sie NIE ins Git.**
Der Keystore ist in `frontend/android/.gitignore` standardmäßig *nicht* ausgeschlossen —
lege ihn außerhalb von `android/` ab oder ergänze die Ignore-Regel.

---

## 0. Voraussetzungen (einmalig, prüfbedürftig gegen die aktuelle Doku)

- **Node 22+** (dieses Projekt ist damit gebaut) und `npm ci` im `frontend/`.
- **Android Studio** (aktuelle stabile Version) inkl. **Android SDK** + einem
  Emulator ODER einem echten Gerät mit aktiviertem USB-Debugging.
- **JDK** passend zu Capacitor 8 / Android Gradle Plugin (Android Studio bringt ein
  geeignetes JDK mit; *prüfbedürftig*, welche JDK-Version die aktuelle AGP verlangt).
- Ein **Google-Play-Entwicklerkonto** (einmalige Gebühr **25 USD**, kein Jahresbeitrag;
  *prüfbedürftig*, ob Google für neue Konten Zusatzauflagen wie Testphasen stellt).

---

## 1. Web-Core mit ABSOLUTER Server-URL bauen

Im nativen WebView lädt die App von `https://localhost` — eine **relative**
`VITE_API_BASE` (`/api/v1`) zeigt dann auf die App selbst, nicht auf den Server.
Der Build **muss** die absolute Basis bekommen (die App warnt sonst laut in der
Konsole — siehe `nativeApiBaseWarning`):

```bash
cd frontend
npm ci
VITE_API_MODE=real \
VITE_API_BASE=https://SERVER/api/v1 \
VITE_APP_VERSION=1.0.0 \
  npm run build            # tsc -b + vite build → dist/
npm run cap:sync           # kopiert dist/ ins native Projekt, registriert Plugins
```

- `VITE_APP_VERSION` wird als `X-Client-Version` mitgesendet (Min-Client-Gate,
  Stufe 1.1). Erhöhe sie synchron zur `versionName` im nativen Projekt.
- CORS/HTTPS: `SERVER` muss die App-Herkunft akzeptieren. Da der Auth-Weg der App
  über den **Body-Transport** läuft (ADR-0018, kein Cross-Site-Cookie), reicht ein
  normaler HTTPS-Endpunkt; kein Cookie-SameSite-Sonderfall nötig.

---

## 2. In Android Studio öffnen, auf Gerät/Emulator laufen lassen

```bash
npm run cap:open:android   # öffnet frontend/android/ in Android Studio
```

In Android Studio: Ziel (Emulator/Gerät) wählen → **Run ▶**. Die App startet den
Web-Core nativ. Smoke-Test:

1. Anmelden (echter Server) — Login funktioniert über den Body-Transport.
2. App **schließen und neu öffnen** → bleibt angemeldet (Refresh-Token aus dem
   Keystore). **Das ist der 2.2-Gewinn.**
3. **Flugmodus an**, ein Protokoll erfassen → Offline-Banner, Punkte landen in der
   Outbox (Stufe 1.3). Flugmodus aus → synchronisiert.
4. App im Flugmodus **neu starten** → bootet in die Shell (Offline-Boot), statt
   auszuloggen.

---

## 3. App-Identität schärfen (vor dem ersten Upload)

- **appId**: `de.wartungsmanager.app` in `frontend/capacitor.config.ts`. ⚠️ Nach dem
  ersten Play-Upload **dauerhaft** — jetzt ist der richtige Zeitpunkt für eine
  abweichende echte Domain. Nach Änderung: `npm run cap:sync`.
- **App-Name / versionName / versionCode**: in `frontend/android/app/build.gradle`
  (`versionName`, `versionCode` bei jedem Store-Upload erhöhen).
- **Icon & Splash** (optional, empfohlen): das echte Logo liegt als
  `frontend/public/icon-512.png` / `icon-maskable-512.png` (Stufe 1.2). Native Icons
  erzeugt am einfachsten `@capacitor/assets` (*prüfbedürftig*, aktuelle Nutzung):
  ```bash
  npx @capacitor/assets generate --android   # liest resources/icon.png + splash.png
  ```
  Ohne diesen Schritt zeigt die App das Capacitor-Standard-Icon.

---

## 4. Signiertes Release-Bundle (AAB) bauen

> **Stand Zweitprüfung Etappe 3:** Die Signatur ist jetzt in Gradle **verdrahtet** (vorher hatte
> der `release`-Buildtype gar keine `signingConfig` — `bundleRelease` hätte ein UNSIGNIERTES Bundle
> erzeugt, das die Play Console ablehnt, und das wäre erst beim Upload aufgefallen).

1. **Upload-Keystore erzeugen** (einmalig, außerhalb von `android/` ablegen):
   ```bash
   keytool -genkey -v -keystore ~/wm-upload.jks -keyalg RSA -keysize 2048 \
     -validity 10000 -alias wm-upload
   ```
   Passwörter sicher notieren — siehe Warnung oben.

   > **Stand Totalprüfung v4 (2026-07-27):** Auf ausdrückliche Freigabe des Herausgebers wurde ein
   > Upload-Keystore erzeugt (`alias wm-upload`, RSA-2048, gültig bis 2053) und dem Nutzer separat
   > (Datei + Passwort) übergeben — **nicht** im Repo. Damit ist ein **signierter** Release-Build
   > belegt: `:app:bundleRelease` BUILD SUCCESSFUL, `app-release.aab` per `jarsigner -verify`
   > bestätigt (CN=Wartungsmanager). **Öffentlicher SHA-256-Fingerprint** des Upload-Keys (für die
   > Play Console / API-Zugriff, KEIN Geheimnis):
   > `22:E7:73:51:D6:2F:8A:3C:54:33:A3:BA:CB:5A:C2:1E:24:9D:76:1D:8F:2C:6B:43:25:EC:7E:46:D8:EC:76:92`
   >
   > Falls du lieber einen Schlüssel unter voller Eigenkontrolle (luftdicht, nie in einer fremden
   > Umgebung) willst: den obigen `keytool`-Befehl auf deinem Rechner ausführen und diesen Key
   > verwenden — dann wird DIESER dein dauerhafter Upload-Key (nur EINEN Key benutzen, ein späterer
   > Wechsel erfordert bei Play den Key-Reset-Prozess).

2. **Zugangsdaten hinterlegen** — eine der beiden Wege, beide ohne Datei im Repo:

   *Weg A (lokal, bequem):* `frontend/android/app/keystore.properties` anlegen:
   ```properties
   storeFile=/absoluter/pfad/zu/wm-upload.jks
   storePassword=…
   keyAlias=wm-upload
   keyPassword=…
   ```
   Die Datei ist von `.gitignore` erfasst (`keystore.properties`, `*.jks`, `*.keystore`, `*.p12`) —
   nachgewiesen mit `git check-ignore`.

   *Weg B (CI/Automatisierung):* die Umgebungsvariablen `WM_KEYSTORE_FILE`,
   `WM_KEYSTORE_PASSWORD`, `WM_KEY_ALIAS`, `WM_KEY_PASSWORD` setzen.

3. **Bundle bauen:**
   ```bash
   cd frontend
   VITE_API_BASE=https://DEIN-SERVER/api/v1 npm run build
   npx cap sync android
   cd android && ./gradlew bundleRelease
   # Ergebnis: app/build/outputs/bundle/release/app-release.aab
   ```
   Fehlen die Zugangsdaten, **bricht der Build mit einer Erklärung ab** statt still etwas
   Unbrauchbares zu erzeugen. Debug-Builds (`./gradlew assembleDebug`) laufen ohne Schlüssel weiter.

4. **Play App Signing aktivieren**, wenn du das Bundle das erste Mal in der Play Console
   hochlädst (Rettungsanker — siehe Warnung oben). Empfehlung: **aktivieren**. Ohne Play App Signing
   ist ein verlorener Schlüssel das Ende dieser App-Eintragung; mit ihm ist nur der Upload-Key
   ersetzbar, und das rettet dich.

---

## 5. Play Console: Eintrag & Rollout (Reihenfolge grob, prüfbedürftig)

1. App anlegen, Store-Eintrag (Beschreibung, Screenshots, Datenschutz-Erklärung).
2. **Data safety / Berechtigungen** wahrheitsgemäß ausfüllen. ⚠️ Rechts-/Datenschutz-
   Angaben (DSGVO, Auftragsverarbeitung, Datenschutzerklärung) sind **juristisch** —
   **ich bin kein Anwalt**; lass das fachlich prüfen.
3. **Internal testing** → dann Closed/Open Testing → Production. Neue Play-Konten
   unterliegen ggf. Test-Auflagen (*prüfbedürftig, nicht bestätigt* — vor dem
   Rollout in der aktuellen Play-Doku nachsehen).

---

## Umgebungs-Grenze dieses Repos (ehrlich)

Der CI-/Entwicklungs-Container hier hat **JDK + Gradle + Node 22**, aber **kein
Android SDK** (`ANDROID_HOME` leer). Beweisbar ist die **Web-↔-Native-Integration**
(`cap add`/`cap sync`, Web-Build, Auth-Transport, Offline) — der **signierte
Gradle-Release-Build und die On-Device-Keystore-Verschlüsselung** laufen
ausschließlich auf einer Maschine mit Android Studio (dieses Runbook).
