# ADR-0017: Android (und später iOS) als Capacitor-Hülle um denselben Web-Core

Status: akzeptiert (2026-07-21, Multi-Plattform Stufe 2.1) · Nutzerentscheidung „Capacitor 8" · Bezug: Stufe-0-Analyse, ADR-0016 (Offline), frontend/capacitor.config.ts

## Kontext
Die Prämisse des Multi-Plattform-Auftrags ist **ein Core, drei Plattformen**
(Web → Android → iOS). Stufe 1 hat den Web-Core app-tauglich gemacht (PWA,
Offline-Erfassung, API-Versionierung). Für Android standen realistisch zur Wahl:

- **TWA (Bubblewrap):** dünne Chrome-Hülle um die PWA. Billigst, aber Android-only
  (iOS hat kein Äquivalent), kaum nativer Zugriff (sichere Token-Ablage, Kamera,
  Hintergrund-Sync), und die Offline-Reload-Grenze aus 1.3 bliebe bestehen.
- **Capacitor 8:** native Hülle um **denselben** Web-Build, mit Brücke zu nativen
  Plugins (Keychain/Keystore-Secure-Storage, Dateisystem, Kamera). Android **und**
  iOS teilen den Core. Mehr Setup, native Toolchain nötig.
- **React-Native-Neuschrieb:** verworfen — wirft den Web-Core weg, widerspricht der
  Prämisse.

## Entscheidung
**Capacitor 8** (verifiziert aktuell: 8.4.2, braucht Node 22+; hier 22.22.2).
Die Hülle lebt in `frontend/` neben dem Web-Build; `webDir: 'dist'`. `npx cap sync`
kopiert den unveränderten Vite-Build in das native Projekt — **kein zweiter Core**.

- **appId `de.wartungsmanager.app`** — reverse-domain. ⚠️ Nach der ERSTEN
  Play-Veröffentlichung **dauerhaft unveränderbar**; jetzt (vor dem ersten Upload)
  noch frei wählbar. Bei abweichender echter Domain vor dem Publish anpassen.
- **Server-URL:** Im nativen WebView lädt die App ihre Assets von `https://localhost`.
  Ein relatives `/api/v1` (Browser-Default hinter Caddy) zeigt dort auf die App
  selbst, NICHT auf den Server. Der **App-Build muss mit absoluter Basis** gebaut
  werden: `VITE_API_BASE=https://DEIN-SERVER/api/v1`. Volle Verdrahtung (inkl.
  app-tauglicher Auth) in Stufe 2.2.
- **Kein Klartext-HTTP:** `androidScheme` bleibt `https` — der Secure-Context aus
  Stufe 1 (Service Worker, WebCrypto, IndexedDB) funktioniert unverändert.
- **Versionierung:** Das native Projekt (`android/`) ist Quellcode und wird
  eingecheckt (Icons, Manifest, Signing-Konfig editiert man dort). Capacitors
  `android/.gitignore` schließt Build-Ausgaben, die kopierten Web-Assets und die
  generierte `capacitor.config.json` aus. **Keystore-Dateien werden NIE committet.**

## Begründung
- **Ein Core:** Derselbe getestete React/Vite-Build läuft im Browser und in der App;
  keine Logik-Dopplung, kein Drift. Stufe 3 (iOS) fügt nur `cap add ios` hinzu.
- **Nativer Zugriff, wenn nötig:** Capacitor-Plugins lösen die 1.3-Auth-Grenze
  (sichere Token-Ablage) in 2.2 — bei TWA ginge das nicht sauber.

## Konsequenzen
- **Bewiesen (2.1):** `npx cap add android` + `npx cap sync android` kopieren den
  Web-Build ins native Projekt; `applicationId` = `de.wartungsmanager.app` steht in
  `android/app/build.gradle`; `index.html`/`sw.js` liegen im nativen Asset-Ordner.
  Frontend unverändert grün: tsc clean, 79 Vitest, Vite-Build.
- **Umgebungs-Grenze:** Dieser Container hat JDK + Gradle + Node 22, aber **kein
  Android SDK** (`ANDROID_HOME` leer). Die signierte AAB + der Store-Upload laufen
  auf der Entwickler-Maschine mit Android Studio (Runbook in Stufe 2.3). Hier
  beweisbar ist die **Web-↔-Native-Integration**, nicht der Gradle-Release-Build.
- **Signing (Stufe 2.3):** ⚠️ Ohne **Play App Signing** ist ein verlorener
  Signing-Key unwiderruflich (App nie wieder aktualisierbar). Empfehlung: Play App
  Signing aktivieren (Google verwahrt den App-Signing-Key; verlorener Upload-Key ist
  dann per Reset ersetzbar). Details + Warnung im Runbook.
