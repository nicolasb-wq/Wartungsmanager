# ADR-0046: iOS-Hülle (Capacitor) vorbereiten

Status: akzeptiert (2026-07-22).
Bezug: `frontend/capacitor.config.ts` (ios-Block), `package.json` (iOS-Skripte),
`@capacitor/ios` (dep), `docs/IOS-RELEASE.md`. Schwester-Entscheidung zu ADR-0017
(Android-Hülle); baut auf ADR-0018 (App-Auth-Transport) + ADR-0045 (Safe-Area).

## Kontext
Android ist seit Stufe 2.1–2.3 als Capacitor-Hülle vorbereitet (Plattform-Ordner,
Config, App-Auth, sichere Token-Ablage, Runbook). iOS fehlte komplett, obwohl der
**gesamte App-Code bereits plattformneutral** ist: `isNativePlatform()` (Capacitor) gilt
für iOS wie Android, das Secure-Storage-Plugin nutzt auf iOS den **Keychain**, und die
Backend-CORS-Policy „app" erlaubt **beide** Native-Origins (`https://localhost` Android,
`capacitor://localhost` iOS). Es fehlte nur die iOS-**Hülle**.

## Entscheidung
iOS als zweite Capacitor-Plattform vorbereiten, **ohne** das native Xcode-Projekt hier zu
erzeugen (geht nur auf einem Mac):
- `@capacitor/ios@8.4.2` als Abhängigkeit (versionsgleich zu `@capacitor/core`).
- `ios`-Block in `capacitor.config.ts`: `contentInset: 'never'` — die Ränder (Notch/Home-
  Indicator) trägt das CSS über `env(safe-area-inset-*)` (ADR-0045), nicht die WebView.
- npm-Skripte: `cap:sync` (alle Plattformen), `cap:sync:ios`, `cap:open:ios` neben den
  bestehenden Android-Skripten.
- `docs/IOS-RELEASE.md`: vollständiges Runbook (Web-Build mit absoluter `VITE_API_BASE` →
  `cap add ios` auf dem Mac → Xcode-Signing → Archive → App Store Connect/TestFlight).

## Begründung
- **Ein Web-Core, zwei Hüllen.** Der React/Vite-Build in `dist/` ist für beide Plattformen
  identisch; iOS braucht nur Config + Runbook, keinen App-Code. Das hält iOS und Android
  auf demselben Stand ohne Code-Duplikat.
- **Insets im CSS, nicht in der Hülle.** `contentInset:'never'` + `env(safe-area-inset-*)`
  (ADR-0045) hält die Safe-Area-Logik an EINER Stelle (Web), plattformübergreifend.
- **CORS war schon bereit.** `capacitor://localhost` steht bereits in der Backend-Policy —
  keine Backend-Änderung nötig, iOS-Calls funktionieren sofort.

## Konsequenzen / Grenzen
- **`cap add ios` nur auf dem Mac.** Der Linux-Container kann das Xcode-Projekt nicht
  erzeugen (kein macOS/Xcode/CocoaPods). Vorbereitet + beweisbar ist die Web-/Config-Seite;
  das native Projekt, der Archive-Build und die Signierung laufen auf dem Mac (Runbook).
  Ehrlich dokumentiert, nicht kaschiert.
- **Bundle-ID dauerhaft.** `de.wartungsmanager.app` ist nach der ersten App-Store-
  Einreichung fix (wie der Android-Package-Name) — jetzt der Zeitpunkt für eine abweichende
  echte Domain.
- **Kosten/Recht.** Apple Developer Program ist ein **wiederkehrender** Jahresbeitrag
  (≈99 USD, prüfbedürftig); App-Privacy-/DSGVO-Angaben sind juristisch — **ich bin kein
  Anwalt**.
- **Bewiesen (im Rahmen des Möglichen):** `@capacitor/ios@8.4.2` installiert, `npx cap ls`
  liest die Config mit dem neuen ios-Block fehlerfrei, tsc + Vite-Build grün. Der
  Xcode-Teil ist per Runbook abgedeckt (Mac-only, hier nicht ausführbar).
