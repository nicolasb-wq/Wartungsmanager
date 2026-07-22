# iOS-Release-Runbook (Wartungsmanager, Capacitor)

Stand: 2026-07-22 (Multi-Plattform) · Bezug: ADR-0046 (iOS-Hülle), ADR-0017
(Capacitor-Hülle Android), ADR-0018 (App-Auth-Transport), ADR-0045 (Safe-Area).
Schwester-Runbook: `ANDROID-RELEASE.md`.

> ⚠️ **Dieses Runbook läuft ausschließlich auf einem Mac mit Xcode.** Anders als
> Android lässt sich eine iOS-App **nicht** unter Linux/Windows bauen — Apple verlangt
> macOS + Xcode + CocoaPods. Der CI-/Entwicklungs-Container dieses Repos kann das native
> iOS-Projekt daher **nicht** erzeugen; er hat nur den Web-Core + die Capacitor-Config
> vorbereitet. `npx cap add ios` und alles danach machst du auf deiner Mac-Maschine
> (oder einem macOS-CI-Runner).

> Konventionen: `SERVER` = deine öffentliche API-Domain (HTTPS), z. B.
> `wartung.example.de`. Befehle laufen im Ordner `frontend/`, wenn nicht anders gesagt.
> „prüfbedürftig" = gegen die aktuelle offizielle Apple-Doku prüfen, weil sich Details
> (Xcode-/iOS-Versionen, App-Store-Regeln, Gebühren) ändern.

---

## ⚠️ ZUERST LESEN: Bundle-ID ist dauerhaft, Signing ist erneuerbar

- Der **Bundle Identifier** (`de.wartungsmanager.app`, identisch zur Android-`appId`) ist
  nach der **ersten App-Store-Einreichung dauerhaft** — wie der Android-Package-Name. Eine
  Änderung danach bedeutet eine **komplett neue App** (neue Nutzer/Bewertungen). Jetzt, vor
  dem ersten Upload, ist er frei wählbar (Reverse-Domain deiner echten Domain).
- **Signing** ist bei Apple weniger fatal als der selbstverwaltete Android-Key: Distribution-
  Zertifikate und Provisioning-Profile lassen sich in **App Store Connect / im Developer-
  Portal neu erzeugen**, wenn sie verloren gehen. „**Automatically manage signing**" in
  Xcode nimmt dir das meiste ab. Der **App-Store-Connect-Account** und das App-Record sind
  aber die dauerhafte Identität — dessen Zugang (Apple-ID mit Team-Rolle) gut sichern.
- **Committe niemals** Zertifikate (`.p12`), Provisioning-Profile oder Apple-Zugangsdaten
  ins Git.

---

## 0. Voraussetzungen (einmalig, prüfbedürftig gegen die aktuelle Doku)

- **Mac** mit aktuellem **macOS** und **Xcode** (aus dem App Store) inkl. Command-Line-Tools.
- **CocoaPods** (`sudo gem install cocoapods` oder via Homebrew) — Capacitor zieht die
  nativen iOS-Abhängigkeiten darüber.
- **Node 22+** und `npm ci` im `frontend/` (wie beim Web-/Android-Build).
- **Apple Developer Program**: kostenpflichtige **Jahres**-Mitgliedschaft (Größenordnung
  ~99 USD/Jahr — *prüfbedürftig*; anders als Googles einmalige 25 USD ist dies ein
  **wiederkehrender** Beitrag; läuft er aus, verschwindet die App aus dem Store).
- Minimale iOS-Version: Capacitor 8 setzt eine Untergrenze (iOS 14+, *prüfbedürftig*).

---

## 1. Web-Core mit ABSOLUTER Server-URL bauen (identisch zu Android)

Im nativen WebView lädt die App von `capacitor://localhost` — eine **relative**
`VITE_API_BASE` (`/api/v1`) zeigt dann auf die App selbst, nicht auf den Server. Der Build
**muss** die absolute Basis bekommen (die App warnt sonst laut in der Konsole —
`nativeApiBaseWarning`):

```bash
cd frontend
npm ci
VITE_API_MODE=real \
VITE_API_BASE=https://SERVER/api/v1 \
VITE_APP_VERSION=1.0.0 \
  npm run build            # tsc -b + vite build → dist/
```

- `VITE_APP_VERSION` reist als `X-Client-Version` (Min-Client-Gate, Stufe 1.1) — synchron
  zur iOS-Version/Build-Nummer erhöhen.
- **CORS**: Der Server akzeptiert die iOS-Herkunft `capacitor://localhost` bereits (Policy
  „app" in `Program.cs`, neben Androids `https://localhost`). Der Auth-Weg läuft über den
  **Body-Transport** (ADR-0018, kein Cross-Site-Cookie) — kein SameSite-Sonderfall.

---

## 2. iOS-Plattform hinzufügen und synchronisieren (auf dem Mac)

```bash
npx cap add ios            # erzeugt frontend/ios/ (Xcode-Projekt) — NUR auf dem Mac
npm run cap:sync:ios       # kopiert dist/ ins native Projekt, installiert Pods, Plugins
```

`cap add ios` legt das Xcode-Projekt einmalig an (danach eingecheckt oder lokal gehalten —
siehe Grenze unten). `cap sync ios` wiederholst du nach jedem Web-Build.

---

## 3. In Xcode öffnen, Signing setzen, auf Gerät/Simulator laufen lassen

```bash
npm run cap:open:ios       # öffnet frontend/ios/App/App.xcworkspace in Xcode
```

In Xcode:
1. **Signing & Capabilities** → dein **Team** wählen, „**Automatically manage signing**"
   aktivieren. Bundle Identifier = `de.wartungsmanager.app` (oder deine Domain).
2. **Version** + **Build** setzen (Build bei jedem Upload erhöhen).
3. Ziel (Simulator/echtes Gerät) wählen → **Run ▶**.

Smoke-Test (wie Android):
1. Anmelden (echter Server) — Login über den Body-Transport.
2. App **schließen und neu öffnen** → bleibt angemeldet (Refresh-Token im **iOS-Keychain**
   über `@aparajita/capacitor-secure-storage`).
3. **Flugmodus an**, ein Protokoll erfassen → Offline-Banner, Outbox (Stufe 1.3); Flugmodus
   aus → synchronisiert.
4. Safe-Area prüfen (ADR-0045): Bottom-Tabs sitzen **über** dem Home-Indicator, Inhalt
   nicht unter der Notch (iPhone mit Notch/Dynamic Island).

---

## 4. App-Identität schärfen (vor dem ersten Upload)

- **Icon & Splash** (empfohlen): das echte Logo liegt als `frontend/public/icon-512.png`
  (Stufe 1.2). Native iOS-Assets am einfachsten mit `@capacitor/assets` (*prüfbedürftig*):
  ```bash
  npx @capacitor/assets generate --ios
  ```
  Ohne diesen Schritt zeigt die App das Capacitor-Standard-Icon.
- **Anzeigename**: in Xcode (Target → General → Display Name) bzw. `appName` in
  `capacitor.config.ts`.

---

## 5. Archivieren & in App Store Connect / TestFlight laden (Reihenfolge grob, prüfbedürftig)

1. In Xcode: Ziel **„Any iOS Device"** → **Product → Archive**.
2. Im Organizer: **Distribute App → App Store Connect → Upload**.
3. In **App Store Connect**: App-Record anlegen (Name, Beschreibung, Screenshots,
   Datenschutz). Build erscheint nach der Verarbeitung.
4. **TestFlight** für internen/externen Test, danach zur **App-Review** einreichen.
5. **Privacy / App Privacy Details** wahrheitsgemäß ausfüllen. ⚠️ Datenschutz-Angaben
   (DSGVO, Auftragsverarbeitung, Datenschutzerklärung, „Sign in with Apple"-Pflichten bei
   Drittanbieter-Login) sind **juristisch** — **ich bin kein Anwalt**; fachlich prüfen lassen.

---

## Umgebungs-Grenze dieses Repos (ehrlich)

Der Container hier hat **Node 22 + die Capacitor-CLI + `@capacitor/ios` als npm-Paket** und
eine **iOS-taugliche `capacitor.config.ts`** — aber **kein macOS/Xcode/CocoaPods**.
Vorbereitet und beweisbar ist die **Web-/Config-Seite** (Web-Build, CORS für
`capacitor://localhost`, Auth-Body-Transport, Keychain-Ablage im Code, Safe-Area). Das
**`cap add ios`, der Xcode-Archive-Build und die Signierung** laufen ausschließlich auf
einer Mac-Maschine (dieses Runbook).
