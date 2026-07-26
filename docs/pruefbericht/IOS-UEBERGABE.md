# iOS-Übergabe — was einen Mac mit Xcode braucht

Zweitprüfung Etappe 4. Stand: 26. Juli 2026.

Diese Datei enthält **nur**, was in dieser Umgebung nicht machbar war. Das ausführliche Runbook
steht in `docs/IOS-RELEASE.md`; hier ist die Übergabe: was du auf dem Mac tun musst, in welcher
Reihenfolge, und was dabei nach heutigem Stand der Apple-Regeln schiefgehen kann.

**Warum nichts davon hier ging:** Apple lässt iOS-Builds ausschließlich auf macOS zu (Xcode +
CocoaPods). `npx cap add ios` erzeugt das native Projekt erst dort; ein `ios/`-Verzeichnis existiert
im Repo bewusst nicht. Das ist keine Lücke im Projekt, sondern Apples Plattformbindung.

---

## ⛔ ZUERST: ein Blocker, der BEIDE Stores betrifft

**Die App erlaubt Selbstregistrierung, bietet aber keine Möglichkeit, das eigene Konto zu löschen.**

Beide Stores verlangen genau das, und zwar seit Jahren:

| Store | Regel | Seit |
|---|---|---|
| Apple | App Store Review Guideline **5.1.1(v)** — wer Kontoerstellung anbietet, muss die Löschung **in der App** anbieten. Deaktivieren oder Sperren genügt ausdrücklich **nicht**. | 30. Juni 2022 |
| Google | **User Data policy** — Löschung in der App **und** über eine Webseite, deren Link im Data-Safety-Formular eingetragen wird. „Deaktivieren/Einfrieren" gilt nicht. | Durchsetzung ab 15. April 2024 |

**Nachgeprüft im Code:** Es gibt keinen Endpunkt und keine Oberfläche dafür. Alle `MapDelete`-Routen
betreffen Fotos, Kunden, Anlagen, Pläne und Zahlungen — nicht das eigene Konto oder den Betrieb.

**Das ist kein Schönheitsfehler, sondern ein Einreichungshindernis.** Die App würde in der Prüfung
abgelehnt, bei Apple wie bei Google.

**Was dem im Weg steht — und deshalb eine Entscheidung braucht:** „Alles löschen" ist hier nicht
zulässig. Rechnungen unterliegen der Aufbewahrungspflicht (GoBD, §147 AO — üblicherweise 10 Jahre),
und die Freeze-Trigger der Datenbank verhindern das Ändern gestellter Rechnungen bewusst.
Google erlaubt genau dafür eine Ausnahme, **wenn man sie offenlegt**: Daten dürfen aus
regulatorischen Gründen aufbewahrt werden, sofern die Aufbewahrung klar benannt wird.

**Meine Empfehlung (Variante A):** derselbe Weg, den das Projekt für Kundendaten schon geht —
Anonymisierung statt Löschung, hier auf Betriebsebene:

1. In den Einstellungen „Betrieb und Konto löschen" (nur Admin, mit Tippbestätigung des
   Betriebsnamens).
2. Sofort: alle Anmeldungen widerrufen, der Betrieb ist gesperrt, 30 Tage Widerrufsfrist
   (Schutz vor Fehlklick und vor einem übernommenen Konto).
3. Nach Ablauf: personenbezogene Daten anonymisieren (Nutzer, Kunden, Objekte, Protokolle,
   Mängelfotos werden gelöscht), Rechnungsbelege bleiben in aufbewahrungspflichtiger Form ohne
   Personenbezug.
4. Eine Seite unter der öffentlichen Domain, die dasselbe ohne App-Installation auslöst (Play
   verlangt diesen Link).
5. Was aufbewahrt wird und wie lange, steht in der Datenschutzerklärung und im Löschdialog.

**Ich habe das NICHT umgesetzt** — es ist eine unumkehrbare Löschfunktion, sie ändert das Datenmodell
(Status am Betrieb, Löschfrist), und die Abwägung Aufbewahrung gegen Löschung ist eine Entscheidung
des Betreibers, nicht des Prüfers. *Ich bin kein Anwalt*; die Fristen und die Formulierung gehören
fachlich abgesegnet. Sag Bescheid, dann baue ich Variante A.

---

## Aktuelle Apple-Anforderungen — nachgeprüft, nicht angenommen

Der Auftrag war ausdrücklich, das zu prüfen. Ergebnis:

### 1. Xcode 26 / iOS-26-SDK ist PFLICHT — die Frist ist verstrichen

Seit **28. April 2026** müssen iOS-Apps mit dem **iOS-26-SDK oder neuer** gebaut werden, praktisch
also mit **Xcode 26+**. Das gilt für neue Apps **und** Updates.

→ **Für dich:** Bevor du irgendetwas anfängst, prüfe `xcodebuild -version`. Ein älteres Xcode kann
die App heute nicht mehr einreichen. Die Anforderung betrifft nur, womit gebaut wird — das
Mindest-iOS deiner Nutzer (Deployment Target) bleibt frei wählbar.

### 2. Privacy-Manifest (`PrivacyInfo.xcprivacy`)

Seit **1. Mai 2024** müssen App und alle Dritt-SDKs, die „Required Reason APIs" nutzen, ein
Privacy-Manifest mitbringen; ohne wird in der Prüfung abgelehnt. Jedes SDK deklariert dabei **sein
eigenes** Manifest — du erklärst nicht die Fremd-SDKs in deinem.

→ **Für dich:** Diese App bringt genau ein Dritt-Plugin mit,
`@aparajita/capacitor-secure-storage` (die sichere Ablage des Refresh-Tokens). Nach `cap add ios` in
Xcode **Product → Analyze → Privacy Report** öffnen und nachsehen, ob Capacitor-Core und dieses
Plugin ihre Manifeste mitliefern. Fehlt eines, ist es ein Fall für den Plugin-Herausgeber, nicht für
dich. Ob die aktuellen Versionen sie mitbringen, konnte ich hier **nicht** prüfen — dazu braucht es
das gebaute Projekt. (**Weiß ich nicht.**)

### 3. Export-Compliance für Verschlüsselung

Die App spricht ausschließlich HTTPS und nutzt die Systemverschlüsselung — das ist der Regelfall
und in der Praxis von der Exportanmeldung freigestellt. Ohne einen Schlüssel in der `Info.plist`
fragt Xcode das aber bei **jedem** Upload erneut.

→ **Für dich:** `ITSAppUsesNonExemptEncryption = NO` in die `Info.plist`, dann ist Ruhe. Prüfe die
Aussage gegen die aktuelle Apple-Doku, wenn ihr später eigene Kryptografie einbaut. (**Glaube ich** —
für Standard-HTTPS gilt es allgemein; ich bin kein Ausfuhrrechtler.)

### 4. App-Privacy-Angaben (Nutrition Label)

In App Store Connect musst du angeben, welche Daten die App erhebt. Diese App erhebt für den
Betrieb: E-Mail und Name der Nutzer, Kundenstammdaten, Anlagen- und Protokolldaten, Fotos. Nichts
davon geht an Dritte, es gibt kein Tracking, keine Werbe-IDs, keine Analytics.

→ **Für dich:** „Data Used to Track You" = nein. „Data Linked to You" = Kontaktdaten und
Nutzungsinhalte. Der Privacy Report aus Punkt 2 hilft beim Ausfüllen.

---

## Reihenfolge auf dem Mac

```bash
xcodebuild -version                       # muss 26 oder höher sein (Punkt 1)
cd frontend
VITE_API_BASE=https://DEIN-SERVER/api/v1 npm run build   # ABSOLUTE URL, sonst zeigt /api auf die App selbst
npx cap add ios
npx cap sync ios
npx cap open ios                          # Xcode
```

In Xcode:

1. **Signing & Capabilities** → Team wählen, „Automatically manage signing" an.
2. **Bundle Identifier** prüfen: `de.wartungsmanager.app` (identisch zur Android-`appId`). **Nach der
   ersten Einreichung dauerhaft** — jetzt ist der letzte Moment für eine Änderung.
3. **Info.plist**: `ITSAppUsesNonExemptEncryption = NO` (Punkt 3).
4. **Product → Analyze → Privacy Report** (Punkt 2).
5. Auf einem **echten Gerät** starten, nicht nur im Simulator — die Geräte-Checkliste
   (`GERAETE-CHECKLISTE.md`, Abschnitt A) gilt unverändert: Kamera, Unterschrift mit dem Finger,
   Safe-Area am Notch, Offline im Flugmodus.
6. **Product → Archive** → **Distribute App** → App Store Connect → TestFlight.

---

## Was im Repo für iOS bereits vorbereitet ist

Damit du nicht danach suchen musst:

| Sache | Wo | Stand |
|---|---|---|
| Bundle-ID / App-Name | `frontend/capacitor.config.ts` | gesetzt, gleich wie Android |
| iOS-Schema `capacitor://localhost` | `capacitor.config.ts`, `ios`-Block | gesetzt; die CORS-Policy „app" im Backend erlaubt diesen Origin |
| Safe-Area (Notch, Home-Indikator) | CSS über `env(safe-area-inset-*)` (ADR-0045) | im Code gesetzt — **auf echter Hardware nie geprüft** |
| Sichere Token-Ablage | `frontend/src/api/refreshStore.ts` + `@aparajita/capacitor-secure-storage` | verdrahtet, native Ablage statt localStorage |
| Absolute API-Basis | `VITE_API_BASE` beim Build | Pflicht, siehe Befehl oben |
| Kein Klartext-HTTP | `allowMixedContent: false` | gesetzt |
| iOS-Runbook | `docs/IOS-RELEASE.md` | 142 Zeilen, unverändert gültig |

## Was iOS-seitig ungeprüft bleibt

Ehrlich, statt als erledigt geführt:

- **Ob das Projekt überhaupt baut.** `cap add ios` lief nie. Erfahrungsgemäß stolpert man an
  CocoaPods-Versionen und Deployment-Target — beides erst auf dem Mac sichtbar.
- **Ob die Privacy-Manifeste der Plugins vorhanden sind** (Punkt 2).
- **Safe-Area am echten Notch** und die Tastatur-Überdeckung in Formularen.
- **Das Verhalten des WebView bei iOS-Updates** — Apple ändert WKWebView-Details zwischen Versionen.

## Quellen (abgerufen 26. Juli 2026)

- [Apple: SDK minimum requirements](https://developer.apple.com/news/upcoming-requirements/?id=02032026a)
- [Apple: Account deletion within apps](https://developer.apple.com/news/upcoming-requirements/?id=06302022b)
- [Apple: Including Third-Party SDK Required API Reasons in App's Manifest](https://developer.apple.com/forums/thread/738203)
- [Google Play: app account deletion requirements](https://support.google.com/googleplay/android-developer/answer/13327111?hl=en)
