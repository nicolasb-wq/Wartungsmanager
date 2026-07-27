# RELEASE-STATUS

**Totalprüfung v2. Stand: 27. Juli 2026 · Branch `release/totalpruefung`.**
(Frühere Fassung: Zweitprüfung Etappe 6, `release/plattform-final` — Inhalt unten weiter gültig,
hier nur um die v2-Ergebnisse ergänzt.)

Ziel des Auftrags war: **am Ende sollen nur noch Server, Domain und (für iOS) ein Mac mit Xcode
fehlen.** Diese Datei sagt, wie weit das stimmt — in drei Listen, und „fertig" heißt hier belegt,
nicht behauptet.

---

## 0. Totalprüfung v2 — was diese Runde ergab

**Kurzfassung:** Der komplette Audit wurde neu gefahren. Etappe 0 (CI) war entgegen der
Auftragsannahme bereits grün (die „7 Fehler" waren überholt). Die Tiefenprüfung fand **16 echte,
belegte Funde** und behob sie alle grün — kein Beschönigen, jeder mit Repro/Test:

| Bereich | Funde (alle behoben) |
|---|---|
| Backend Logik/Sicherheit/Daten (A) | V2-1…V2-11 — u. a. **V2-5** (Konto-/Betriebslöschung crashte für jeden Betrieb ≥2 Kunden ⇒ DSGVO/Store-Löschung lief NIE; auf Wegwerf-DB reproduziert) und **V2-1** (der als „behoben" geführte P-11-Fix war nie im Code) |
| Frische-Augen-Regression (A, Pass 5) | V2-12 (UTC-statt-Berlin-Tag an 5 weiteren Backend-Stellen) |
| Frontend (C) | FE-1 (Offline-Phantombuchungen, Z-34-Familie dateiübergreifend), FE-2 (UTC/Berlin im Frontend), FE-3 (farbloser Warnbanner), B7 (Dashboard „stilles 0") |
| Deploy (F) | HSTS fehlte, „Mail optional"-Widerspruch (hätte die ganze Seite am ersten Deploy unten gehalten), preflight-Lücken |

**Zusätzlich:** 3 Regressionswächter (CI-Zeitzonen-Gate, Vertrags-Zustandsautomat, Schema-Index-Test),
die diese Fehler-*Familien* künftig fernhalten. Belege durchgängig grün auf echtem CI: Integration,
SQL/RLS-Suite, Vitest 245, Unit 289, 0 Build-Warnungen; lokale Go-Live-Generalprobe (56 Migrationen
empty→current, API startet, Health/Version/Register/Me grün).

**Ehrlich offen (nicht datenkritisch):** Design-Politur (`GERAETE-CHECKLISTE.md`: Skelette, Retry,
Filter-Reset, Formular-Schutz, Mandant-Sichtbarkeit) und die weiteren „leichten" Verbesserungen aus
`VERBESSERUNGEN.md`. Frontend-Tiefe wurde in v2 auf Logik/Sicherheit/Design geprüft; eine
vollständige Datei-für-Datei-Zeichnung des Frontends in `PRUEFABDECKUNG.md` steht als ehrliche
Teilabdeckung aus (dort so ausgewiesen).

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
| **Konto- und Betriebslöschung in der App** (Store-Pflicht Apple + Google) | 7 Integrationstests + `konto-loeschen-e2e` im echten Browser (Z-25) |
| **Verschiebe-Link läuft ab und lässt sich widerrufen** | 11 Unit- + 7 Integrationstests (Z-5); Mutationsprobe für den Widerruf |
| **Offline-Spiegel greift unabhängig davon, über welche Seite man einsteigt** | statische Prüfung über alle `queryKey` (Z-34); deckte gleich eine zweite Fundstelle auf |
| Ein gescheitertes Cache-Schreiben kippt nicht den erfolgreichen Abruf | Vitest-Fall (Z-33), gegen den alten Code rot |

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

**328 Integration** · 288 Unit · **246 Vitest** · 5 SQL-Suiten · **32 Browser-E2E** · 2 Disaster-Drills.
**Abschluss: vier Vollläufe hintereinander grün**, alle sechs Ebenen, 32/32 E2E.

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
der **bewiesene Android-Build** (die Egress-Richtlinie dieser Umgebung sperrt den AGP-Host).
Die Konto-Löschung (Z-25) war der zweite Punkt und ist **erledigt** — sie steht jetzt mit Beleg
in Liste 1.
