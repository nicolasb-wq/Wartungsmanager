# RELEASE-STATUS

Zweitprüfung Etappe 6. Stand: 26. Juli 2026 · Branch `release/plattform-final`.

Ziel des Auftrags war: **am Ende sollen nur noch Server, Domain und (für iOS) ein Mac mit Xcode
fehlen.** Diese Datei sagt, wie weit das stimmt — in drei Listen, und „fertig" heißt hier belegt,
nicht behauptet.

---

## 1. FERTIG — mit Beleg

Jede Zeile nennt, **womit** sie belegt ist. Nichts steht hier, weil es plausibel wirkt.

### Fachlichkeit

| Sache | Beleg |
|---|---|
| Kunden, Objekte, Räume, Anlagen, Wartungspläne, Aufgaben | 321 Integrationstests gegen echtes PostgreSQL |
| Terminierung (einzeln, Batch), Einsatzplan, Auslastung | Integrationstests + `kernpfad`-E2E im Browser |
| Wartungsprotokoll mit Checkliste, Messwerten, Fotos, Unterschrift, Einfrieren | Smoke-Test bis zum gerenderten PDF; SQL-Freeze-Tests |
| Mängel → Angebot → Rechnung → Zahlung → Mahnwesen | Unit-Tests der Geldmathematik + Integrationstests + 6 E2E |
| Wartungsverträge inkl. Abrechnung, Verlängerung, Indexierung, MRR/ARR | Integrationstests + `vertrag-e2e` |
| Lager/Material inkl. Buchung beim Rechnungsstellen | `lager-e2e`, `material-rechnung-e2e` |
| Auswertungen, CSV-Export, DSGVO-Auskunft und -Löschung | SQL-Suite (`gdpr_anonymize_test`), `gdpr-pdf-e2e`, `auswertung-e2e` |
| Offline-Betrieb: Erfassen, Starten, Fotos, Umterminieren, Zuweisen, Nachladen | 11 Offline-E2E im echten Browser mit echtem Flugmodus |
| Rollen (Admin/Büro/Techniker) über alle Routen | `rollen-routen-e2e` + `RoleAuthorizationTests` |
| Passwort-Reset durch den Admin inkl. Sitzungswiderruf | `PasswortResetTests` + `passwort-reset-e2e` |
| Offline-Speicher übersteht eine gescheiterte oder geschlossene IndexedDB-Verbindung | 5 neue Vitest-Tests (Z-26); gegen den alten Code 4 davon rot |
| Offline-Start nutzt die gecachte Vorlage, egal warum der Abruf scheiterte | 2 neue Komponententests (Z-29); gegen den alten Code 1 davon rot |
| Keine zwei Knöpfe mit gleichem Namen auf einer Seite (Screenreader + Testbarkeit) | statische Prüfung über alle Seiten (Z-30); rot mit wieder eingebauter Dublette |

### Mandantentrennung

| Sache | Beleg |
|---|---|
| Lesewege strikt getrennt | Erstprüfung: 27-Punkte-Review + RLS-Tests, keine Lücke |
| **Schreibwege strikt getrennt** | **21 Angriffstests** (`MandantenAngriffTests`) über alle Schreibrouten; vor der Korrektur waren 4 rot |
| Nummernkreise je Betrieb getrennt | eigener Test (beide Betriebe bekommen Rechnung Nr. 1) |
| Hintergrundjobs org-gescopet | `MaintenanceJobsTests` |
| RLS überlebt einen Restore | Restore-Drill, echt gefahren |

### Betriebssicherheit

| Sache | Beleg |
|---|---|
| PDF-Erzeugung fällt aus ⇒ 503 mit Erklärung, kein 500 | `PdfNichtVerfuegbarTests` |
| Mailserver fällt aus ⇒ 503, Mahnstand bleibt unberührt | `MailAusfallTests` |
| Ohne SMTP startet die API in Produktion **nicht** | Generalprobe: Startabbruch vorgeführt |
| Sammelläufe isolieren pro Element und melden Fehlschläge | Unit- und Integrationstests, Anzeige in der Oberfläche |
| Backup: verschlüsselt, wiederherstellbar, kein Klartext-Rest bei Fehlern | Restore-Drill + Verschlüsselungs-Drill inkl. Fehlerfall |
| Backup-Ausfall wird sichtbar | Healthcheck auf Erfolgs-Zeitstempel (36 h) |
| Geänderte Migration bricht den Start ab | `migrate.sh`, harter Abbruch mit beiden Prüfsummen |
| Rate-Limit greift | Generalprobe: 429 nach 9 Fehlversuchen |

### Oberfläche und Geräte

| Sache | Beleg |
|---|---|
| Navigation in 5 Formaten, **beide Ausrichtungen** | `geraete-zustaende-e2e`, gemessen |
| Kein horizontaler Überlauf | gemessen, Δ = 0 px in allen fünf Formaten |
| Touch-Ziele ≥ 44 px | gemessene Boundingbox, nicht CSS-Klasse |
| Ladefehler ≠ Leerzustand | erzwungener API-Abbruch, Anzeige geprüft |
| Barrierefreiheit ohne blockierende Verstöße | axe-core, hell und dunkel |

### Testabdeckung insgesamt

321 Integration · 277 Unit · **239 Vitest** · 5 SQL-Suiten · **31 Browser-E2E** · 2 Disaster-Drills.
**Abschluss: vier Vollläufe hintereinander grün**, alle sechs Ebenen, 31/31 E2E.

**Zur Verlässlichkeit dieser Zahlen — das gehört dazu.** Der Gesamtlauf war in dieser Etappe
mehrfach sporadisch rot, und die Suche danach hat drei echte Fehler gefunden (Z-26 und Z-29 im
Produkt, Z-27 im Test-Harness) sowie zwei meiner eigenen Hypothesen widerlegt. **Z-27 wiegt für
diese Tabelle am schwersten:** verwaiste Server aus früheren Läufen führten dazu, dass Profil C
gegen den falschen Build getestet hat. Alle Ergebnisse hier sind **nach** dieser Korrektur neu
erhoben. Die wahrscheinlichste Ursache des Rots war am Ende meine eigene Parallellast auf einer
Maschine mit vier Kernen — belegt durch eine Serie von Vollläufen ohne Parallelarbeit, aber als
**„Glaube ich"** gekennzeichnet, nicht als bewiesen. Vollständig in `TESTPROTOKOLL.md`,
Abschnitt 10, und `ZWEITPRUEFUNG.md`, Etappe 6.

---

## 2. RESTLISTE — braucht Server und Domain (oder eine Entscheidung von dir)

### Was nur Server und Domain braucht

| Punkt | Wo beschrieben |
|---|---|
| Server mieten, Domain zeigen lassen, Ports 80/443 öffnen | `GO-LIVE.md`, Abschnitt 1 |
| SMTP-Zugang besorgen — **ohne ihn startet die API nicht** | `GO-LIVE.md`, Abschnitt 1 |
| `deploy/.env` ausfüllen, `preflight.sh` grün bekommen | `GO-LIVE.md`, Abschnitt 2 |
| `docker compose up -d --build`, danach `smoke-test.mjs` | `GO-LIVE.md`, Abschnitte 3–4 |
| **Zweites Admin-Konto anlegen** (keine Passwort-Selbstbedienung!) | `GO-LIVE.md`, Abschnitt 5 |
| Rechtstexte und Betriebsdaten füllen | `GO-LIVE.md`, Abschnitt 5 |
| Testmodus erst nach Probeversand abschalten | `GO-LIVE.md`, Abschnitt 5 |
| Backup am Tag danach kontrollieren, Off-Site-Abgleich lesen | `GO-LIVE.md`, Abschnitt 6 |
| CSP und Permissions-Policy setzen (Vorschlag + Prüfweg liegt bereit) | `GO-LIVE.md`, „Zwei Härtungen" |
| PITR-Drill einmal fahren | `GO-LIVE.md`, Abschnitt 7 |

### Was eine Entscheidung von dir braucht

| Punkt | Warum ich es nicht entschieden habe |
|---|---|
| **Z-25: Konto-Löschung in der App** | Ablehnungsgrund bei Apple **und** Google. Unumkehrbare Funktion, Datenmodell-Änderung, und die Abwägung „löschen gegen aufbewahren" (GoBD, 10 Jahre für Rechnungen) gehört dem Betreiber. Empfehlung liegt vor (`IOS-UEBERGABE.md`) — sag Bescheid, dann baue ich sie. |
| **Z-5 (aus der Erstprüfung): Ablauf + Widerruf für den Verschiebe-Token** | Braucht eine Übergangsfrist, in der beide Token-Formate gelten. Entscheidung war „umsetzen mit Übergangsfrist", noch nicht gebaut. |
| age-Verschlüsselung der Backups ja/nein | Verlorene private Identität = unlesbare Backups. Das ist deine Risikoentscheidung. |
| Play App Signing aktivieren | Empfehlung: **ja**. Ohne ist ein verlorener Schlüssel das Ende dieser App-Eintragung. |

### Android — verdrahtet, aber nicht bewiesen

Signatur, Sicherungs-Ausschluss, Versionierung und die `.gitignore`-Absicherung sind fertig
(Z-21 bis Z-24). Der **Build selbst ist hier nie gelaufen**: das Android-Gradle-Plugin liegt unter
`dl.google.com/dl/android/maven2` und dieser Host ist von der Egress-Richtlinie dieser Umgebung
gesperrt (403). Auf einer Maschine mit Netzzugang dorthin sind es drei Befehle
(`ZWEITPRUEFUNG.md`, Etappe 3). Erst wenn die durchlaufen, gehört Android in Liste 1.

---

## 3. MAC-LISTE — braucht einen Mac mit Xcode 26+

Vollständig in `docs/pruefbericht/IOS-UEBERGABE.md`. Kurzfassung:

| Punkt | Anmerkung |
|---|---|
| `xcodebuild -version` prüfen | **Xcode 26+ ist Pflicht** — die Frist lief am 28. April 2026 ab |
| `npx cap add ios` + `cap sync` | erzeugt das native Projekt; es existiert im Repo bewusst nicht |
| Signing (Team, automatisch verwalten) | bei Apple erneuerbar, anders als der Android-Key |
| `ITSAppUsesNonExemptEncryption = NO` in die Info.plist | sonst fragt Xcode bei jedem Upload |
| Privacy Report prüfen (`PrivacyInfo.xcprivacy`) | betrifft das eine Dritt-Plugin; ob es sein Manifest mitbringt: **ungeprüft** |
| App-Privacy-Angaben in App Store Connect | kein Tracking, keine Werbe-IDs — Vorlage in der Übergabe |
| Auf **echter** Hardware durchspielen | Kamera, Finger-Unterschrift, Safe-Area am Notch, Flugmodus |
| Archive → TestFlight → Review | Reihenfolge in `IOS-RELEASE.md` |

Dazu die geräteabhängigen Prüfungen aus `GERAETE-CHECKLISTE.md`, die für **jede** Plattform gelten:
echte Touch-Eingabe, Kamera, Sonnenlicht, Handschuhe, Systemschriftgröße, schwaches Netz, Drucken.

---

## Ist das Ziel erreicht?

**Fast — mit einer Einschränkung, die ich nicht übergehen kann.**

Für den **Webbetrieb** stimmt es: es fehlen Server, Domain und ein SMTP-Zugang. Der Rest ist
belegt, und die Generalprobe hat den Weg bis zum gerenderten PDF durchgespielt.

Für die **App-Stores** stimmt es nicht ganz. Zwei Dinge fehlen unabhängig von Hardware:
die **Konto-Löschung** (Z-25, Ablehnungsgrund bei beiden Stores) und der **bewiesene
Android-Build**. Beides steht in Liste 2, nicht in Liste 1 — genau deshalb gibt es diese Trennung.
