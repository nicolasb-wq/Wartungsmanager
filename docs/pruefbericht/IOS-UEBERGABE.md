# iOS-Übergabe — was einen Mac mit Xcode braucht

Zweitprüfung Etappe 4. Stand: 26. Juli 2026.

> **Totalprüfung v4 — erneut gegengeprüft am 27. Juli 2026 (Bestätigt):** Die vier
> Apple-Anforderungen unten sind unverändert gültig. Die SDK-Pflicht (Xcode 26 / iOS-26-SDK ab
> 28.04.2026) gilt **ausdrücklich auch für iPadOS 26** und für universelle Apps. Neu ergänzt:
> der **iPad-Abschnitt** (v4 verlangt „inkl. Tablet"). Quellen unten aktualisiert.

Diese Datei enthält **nur**, was in dieser Umgebung nicht machbar war. Das ausführliche Runbook
steht in `docs/IOS-RELEASE.md`; hier ist die Übergabe: was du auf dem Mac tun musst, in welcher
Reihenfolge, und was dabei nach heutigem Stand der Apple-Regeln schiefgehen kann.

**Warum nichts davon hier ging:** Apple lässt iOS-Builds ausschließlich auf macOS zu (Xcode +
CocoaPods). `npx cap add ios` erzeugt das native Projekt erst dort; ein `ios/`-Verzeichnis existiert
im Repo bewusst nicht. Das ist keine Lücke im Projekt, sondern Apples Plattformbindung.

---

## ✅ ERLEDIGT: der Blocker, der BEIDE Stores betraf

**Die App bietet die Konto- und Betriebslöschung jetzt in der App an** (Befund Z-25, umgesetzt
in Etappe 6). Das war der einzige Punkt, der eine Einreichung unabhängig von Hardware blockiert
hätte.

| Store | Regel | Erfüllt durch |
|---|---|---|
| Apple | Review Guideline **5.1.1(v)** — wer Kontoerstellung anbietet, muss die Löschung **in der App** anbieten. Deaktivieren genügt ausdrücklich nicht. | Einstellungen → „Betrieb und Konto löschen" |
| Google | **User Data policy** — Löschung in der App **und** über eine Webseite, deren Link im Data-Safety-Formular steht. | Dieselbe Seite: die Anwendung läuft im Browser. **Link fürs Formular: `https://DEINE-DOMAIN/einstellungen`** |

**So funktioniert es (Variante A — Anonymisierung statt Löschung):**

1. Admin öffnet Einstellungen → „Betrieb und Konto löschen".
2. Bestätigung durch **zeichengenaues Eintippen des Betriebsnamens** — bewusst kein Ja/Nein-Dialog.
3. **30 Tage Widerrufsfrist.** Der Betrieb arbeitet in dieser Zeit normal weiter, ein Banner zeigt
   den Stichtag, ein Klick widerruft. Die Frist schützt vor dem Fehlklick **und** davor, dass ein
   übernommenes Konto in derselben Minute unwiederbringlich zerstört wird.
4. Am Stichtag anonymisiert der Nachtjob: Nutzer (Anmeldung unmöglich), Kunden, Objekte,
   Protokolle, Fotos, Betriebsdaten. **Rechnungsbelege bleiben** in aufbewahrungspflichtiger Form
   ohne Personenbezug.

**Was du für das Data-Safety-Formular bei Google brauchst:**

- Löschweg in der App: ja, Einstellungen → Betrieb und Konto löschen.
- Webseiten-Link: `https://DEINE-DOMAIN/einstellungen`.
- **Offenlegen, dass Daten teilweise aufbewahrt werden:** „Rechnungsbelege werden aus
  steuerrechtlichen Gründen (GoBD, §147 AO) für die gesetzliche Aufbewahrungsfrist in
  anonymisierter Form aufbewahrt." Google erlaubt diese Ausnahme ausdrücklich — **aber nur, wenn
  sie genannt wird.** Ohne diese Angabe ist die Angabe unvollständig.

**Was du noch selbst tun musst:** die Aufbewahrung in **deiner Datenschutzerklärung** benennen.
*Ich bin kein Anwalt* — die Fristen und die Formulierung gehören fachlich abgesegnet. Der Text im
Löschdialog nennt sie bereits, die Datenschutzerklärung ist deine.

**Belegt durch:** 7 Integrationstests gegen echte API und Datenbank (Frist, Widerruf, falscher
Name, Rollen, Mandantentrennung, Ausführung, keine Anmeldung danach) und einen Browser-E2E, der
genau den Weg geht, den ein Store-Prüfer gehen würde.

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

### 5. iPad (v4 — „inkl. Tablet")

Die App ist eine Capacitor-WebView. Capacitor erzeugt das iOS-Projekt **universell** (iPhone **und**
iPad) — es gibt im Repo KEINE iPhone-Beschränkung (`UIDeviceFamily`) und KEINE Orientierungs-Sperre
(die `capacitor.config.ts` setzt keine `orientation`; die responsive Oberfläche trägt beide Lagen).
Damit läuft die App auf dem iPad ohne Extra-Build; die Design-Prüfung deckt **375–1440 px** ab, und
alle iPad-Größen (Hochkant 768–1024, Quer 1024–1366 px) liegen in diesem Fenster.

→ **Für dich, auf dem Mac / iPad:**
- **iPad-Screenshots sind Pflicht**, weil die App universell ist. Ist die iPad-Oberfläche im Kern
  wie die iPhone-Version (bei uns: dieselbe responsive Ansicht, nur breiter), genügen erfahrungsgemäß
  3–5 iPad-Screenshots in App Store Connect.
- **iPadOS 26 hat das Multitasking auf frei skalierbare Fenster umgestellt.** Prüfe die App in
  **Split View / einem verkleinerten Fenster**: Da die Oberfläche schon bei 375 px sauber umbricht
  (kein horizontales Scrollen, Design-Regel 7/12), sollte das tragen — auf echter Hardware aber
  **nie geprüft** (Mac-Grenze). **Unsicher.**
- Kein iPad-spezifischer Store-Blocker über die vier Punkte oben hinaus bekannt (Konto-Löschung,
  Privacy-Manifest, Export-Compliance, Nutrition Label gelten geräteunabhängig). **Bestätigt** für
  den Stand 27.07.2026.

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
- **iPad Split View / skalierbares Fenster (iPadOS 26)** — die responsive Oberfläche sollte tragen,
  auf echter iPad-Hardware aber nie geprüft (Mac-Grenze).

## Quellen (abgerufen 26. Juli 2026, gegengeprüft 27. Juli 2026)

- [Apple: SDK minimum requirements (iOS/iPadOS 26 ab 28.04.2026)](https://developer.apple.com/news/upcoming-requirements/?id=02032026a)
- [Apple: Account deletion within apps](https://developer.apple.com/news/upcoming-requirements/?id=06302022b)
- [Apple: Including Third-Party SDK Required API Reasons in App's Manifest](https://developer.apple.com/forums/thread/738203)
- [Google Play: app account deletion requirements](https://support.google.com/googleplay/android-developer/answer/13327111?hl=en)
- [9to5Mac: Apple updates minimum SDK requirements (03.02.2026)](https://9to5mac.com/2026/02/03/apple-to-update-minimum-sdk-requirements-for-all-app-store-submissions/)
- [App-Store-Screenshot-Größen & -Regeln 2026 (iPad-Screenshots)](https://www.mobileaction.co/guide/app-screenshot-sizes-and-guidelines-for-the-app-store/)
- [iPadOS 26 Multitasking-Guide (skalierbare Fenster)](https://slatepad.org/2026/01/24/ipados-26-multitasking-guide/)
