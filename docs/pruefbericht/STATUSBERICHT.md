# STATUSBERICHT — Tiefenprüfung Wartungsmanager

**Datum:** 2026-07-26 · **Branch:** `pruefung/tiefenpruefung-2026-07-26`
**Ausgangsstand:** Tag `pruefung-ausgangszustand-2026-07-26` (`330db18`)

Konfidenz-Marker: **Bestätigt** (durch Test/Repro belegt) · **Glaube ich** (Code gelesen, nicht ausgeführt) ·
**Unsicher** · **Weiß ich nicht.**

---

## 0. Gesamturteil in drei Sätzen

**Bestätigt:** Die Anwendung ist technisch deutlich reifer als ein typisches Projekt dieser Größe —
die Mandantentrennung ist zweischichtig und hält einer gezielten Prüfung stand, die Geld-Arithmetik
ist in Cent und nachgerechnet korrekt, und es gibt vier echte Testebenen mit über 800 Tests.

**Bestätigt:** Trotzdem war der Basislauf beim Start dieser Prüfung **rot** (ein E2E-Test), und die
Prüfung hat einen Fehler gefunden, der **falsche Geldbeträge an die Kundschaft** schickt (P-08) —
also genau die Klasse Fehler, die eine grüne Testsuite nicht abfängt.

**Bestätigt:** Der größte Reifegrad-Mangel ist kein Bug, sondern eine **Lücke**: es gibt keinerlei
Passwort-Wiederherstellung (P-05). Für einen echten Pilotbetrieb ist das ein Blocker.

---

## 1. Was die Software kann (nachgewiesen, nicht behauptet)

Grundlage: 120 HTTP-Endpunkte, 5 Hintergrundjobs, 22 Frontend-Seiten, 31 Datenbanktabellen — alle
in Etappe 1 einzeln inventarisiert (siehe `TESTPROTOKOLL.md`, Abschnitt Inventar).

| Bereich | Was nachweislich funktioniert | Beleg |
|---|---|---|
| **Mandantentrennung** | Zwei Schichten: EF-Query-Filter auf jeder `ITenantEntity` **plus** PostgreSQL-RLS mit `FORCE ROW LEVEL SECURITY`. Ohne Org-Kontext wirft der Zugriff (fail-closed). Die Org stammt ausschließlich aus der validierten JWT-Claim — **kein einziger Endpunkt** akzeptiert eine `organizationId` aus Body/Query/Route. | **Bestätigt** · SQL-Suite + `RlsThroughEfTests` + 27 einzeln geprüfte Punkte im Sicherheits-Durchgang |
| **Belegkette** | Angebot → Rechnung → Zahlung → Mahnung, Geld durchgängig in Cent, eine einzige Rundungsquelle (`QuoteMath`, kaufmännisch `AwayFromZero`). Rechnungsnummern atomar per `UPDATE … RETURNING`. | **Bestätigt** · nachgerechnet: 1 ct @19 % → 0 Steuer; 3 ct → 1 ct; 0,33 × 999 ct → 330 |
| **Wartungsverträge** | Entwurf → aktiv → gekündigt, automatische Abrechnung je Periode, Rabatt, Preisgleitklausel, Auto-Verlängerung, Anlagen-Abdeckung, Ablauf-Erinnerung. Periodenmathematik driftfrei (vom Vertragsbeginn abgeleitet, nicht per wiederholtem `AddMonths`). | **Bestätigt** · 275 Unit-Tests, davon ~40 Vertragsmathematik |
| **Wartungsprotokoll** | Checkliste, Messwerte, Mängel mit mehreren Fotos, Unterschrift, Einfrieren beim Abschluss (DB-Trigger), Prüfsumme, PDF über echtes Chromium. | **Bestätigt** · Integrationstests gegen echtes Chromium (`%PDF`, > 1000 Byte) |
| **Offline-Betrieb** | Drei getrennte Outboxen (Protokoll, Anlagen, Aufgaben) in IndexedDB, Auto-Sync, Konfliktauflösung (LWW feldweise), Positions-Reconciliation, Service Worker cached **niemals** `/api`. | **Bestätigt** · 12 Offline-E2E-Skripte im Browser, alle grün |
| **DSGVO** | Auskunft (Art. 15) als JSON **und** PDF, Anonymisierung per DB-Funktion inkl. Redaktion der Audit-Freitexte, Aufbewahrungsfristen mit Bericht. Alles admin-only und auditiert. | **Bestätigt** · `GdprExportTests`, `GdprAnonymizeTests`, `gdpr-pdf-e2e` |
| **Betrieb** | Backups mit Verschlüsselung (age), PITR über WAL-Archivierung, Off-Site-Spiegel, Restore-Drills als Skript, idempotenter Migrationslauf, getrennte DB-Rollen. | **Glaube ich** · Skripte gelesen und plausibel; in dieser Prüfung **nicht** real ausgeführt |

---

## 2. Was die Software noch NICHT kann

| Lücke | Auswirkung | Konfidenz |
|---|---|---|
| **Keine Passwort-Wiederherstellung** — kein „Passwort vergessen", und der vorhandene Admin-Reset-Endpunkt hat **keine Oberfläche** | Vergisst der einzige Admin sein Passwort, ist der Betrieb dauerhaft ausgesperrt (Rettung nur per DB-Eingriff). Techniker-Passwörter sind über die UI nicht zurücksetzbar. | **Bestätigt** (P-05) |
| **Keine Storno-Rückbuchung im Lager** | Wird eine Rechnung storniert, bleibt der Materialabgang gebucht — Korrektur nur von Hand. | **Bestätigt** (dokumentierte Grenze in NEXT.md) |
| **Kein Lieferanten-/Bestellwesen, keine Chargen/Serien, kein Lagerwert** | Lager ist reine Bestandsführung. | **Bestätigt** |
| **Keine Buchhaltung** | „Umsatz" = Zahlungseingang (Ist-Prinzip); kein Gewinn, keine Kostenrechnung, keine DATEV-Schnittstelle. | **Bestätigt** |
| **Keine 404-Seite im Frontend** | Ein Tippfehler in der URL rendert eine leere Shell statt einer Fehlermeldung. | **Bestätigt** |
| **Routen sind nicht rollengeschützt** — nur die Menüpunkte | Ein Techniker, der `/lager` direkt aufruft, sieht die Seite in einen Backend-403 laufen statt einer sauberen Sperre. Kein Datenleck (der Server hält dicht), aber unsauber. | **Bestätigt** |
| **Toter API-Code im Frontend** | `myUnreadCount` (kein Ungelesen-Badge für Techniker), `setPassword` (keine UI), `updateAsset` (durch Merge-Pfad ersetzt) sind implementiert, aber unbenutzt. | **Bestätigt** |
| **Kein Sende-Verlauf je Beleg, keine Empfangsbestätigung** | Man sieht im Audit, DASS gesendet wurde, aber nicht den Zustellstatus. | **Bestätigt** |
| **Echter Mailversand braucht SMTP-Zugangsdaten** | Ohne `Mail:Host` wird nur geloggt — in dieser Umgebung nie real versendet. | **Bestätigt** |

---

## 3. Stärken — und warum

1. **Die Mandantentrennung ist die beste Einzelentscheidung des Projekts.** **Bestätigt.** Zwei
   unabhängige Schichten, und die zweite (RLS) sitzt in der Datenbank, wo sie auch ein Anwendungsbug
   nicht umgehen kann. `FORCE ROW LEVEL SECURITY` gilt sogar für den Tabelleneigentümer. Die vier
   Stellen mit `IgnoreQueryFilters` sind allesamt anonyme Vor-Auth-Pfade und jeweils durch eine eng
   gefasste RLS-Policy auf **genau eine Zeile** begrenzt. Es gibt **kein einziges** `.Include` im
   Backend — die klassische Leckklasse „über Navigation Property" existiert gar nicht.
2. **Geld ist konsequent in Cent, mit genau einer Rundungsquelle.** **Bestätigt** durch eigenes
   Nachrechnen: je Zeile kaufmännisch runden, dann summieren, MwSt auf die Netto-Summe. Kein
   `double`, keine doppelte Rundung. Repository, PDF, CSV und Auswertung teilen sich dieselbe Mathematik.
3. **Die Testpyramide ist echt, nicht dekorativ.** **Bestätigt.** Unit-Tests ohne DB, Integrationstests
   gegen ein **echtes** PostgreSQL mit allen 50 Migrationen, Browser-E2E gegen echtes Chromium,
   plus eine reine SQL-Suite für die RLS-Policies. Das ist mehr Ebenen als in vielen Produktivsystemen.
4. **Fail-closed als durchgehendes Muster.** **Bestätigt.** Fehlender Tenant-Kontext wirft, statt still
   alles zu zeigen. Ungültige Tokens enden einheitlich in 404 ohne Enumerationssignal. Der
   Kill-Switch für externen Mailversand ist für die App-Rolle nur lesbar.
5. **Die Dokumentation nennt Grenzen offen.** **Bestätigt.** 15 ausdrückliche „Ehrliche Grenze"-Absätze
   in `NEXT.md`, ADRs für jede größere Entscheidung. Das ist selten und hat diese Prüfung beschleunigt.

---

## 4. Schwachstellen — mit konkreten Stellen

1. **Nebenläufigkeit ist der blinde Fleck.** **Bestätigt** (Code) / **Glaube ich** (Ausnutzbarkeit).
   Es gibt **keinen einzigen** Nebenläufigkeits-Token im Datenmodell (Suche nach
   `IsRowVersion|IsConcurrencyToken|xmin`: 0 Treffer) und kein `FOR UPDATE`. Kritische Zustandswechsel
   lesen ungesperrt und schreiben unbedingt: `InvoiceRepository.SetStatusAsync:336`,
   `ContractBillingService.BillNowAsync:67`. Folge: doppelte Vertragsabrechnung (P-10) und Lücken im
   Rechnungsnummernkreis (P-13). Beides ist ohne Rennen-Test nicht sauber zu schließen.
2. **Geldpfade wurden je Feature getestet, aber nicht in Kombination.** **Bestätigt.** Mahnwesen und
   Teilzahlungen sind einzeln korrekt — **zusammen** ergaben sie eine falsche Forderung (P-08).
   Der Fehler lebte über Monate in einer grünen Suite, weil kein Test „Teilzahlung **und** Mahnung"
   kombinierte.
3. **Rollen-Granularität ist an zwei Stellen von der eigenen Entscheidung abgedriftet.** **Bestätigt.**
   ADR-0014 nennt als Feldarbeit „Anlagen anlegen/ändern, Räume anlegen" — der Kunden-Voll-Export
   (P-02, behoben) und das Anlagen-**Löschen** standen trotzdem jeder Rolle offen.
4. **Sitzungs-Widerruf greift beim Passwort-Reset nicht.** **Bestätigt** (P-14, behoben). Der
   naheliegendste Reflex auf eine Kontoübernahme war wirkungslos.
5. **Anonyme Token laufen nie ab.** **Bestätigt.** Der Umtermin-Token trägt nur die Aufgaben-Id —
   kein Ablauf, keine Version, kein Widerruf. Wer den Link je in die Hände bekommt, kann dauerhaft
   Kunden- und Termindaten lesen. Der ICS-Feed hat eine Token-Version, der Umtermin-Link nicht.
6. **Ein Konfigurationsfehler legt die gesamte Automatik lautlos still.** **Bestätigt.** Fehlt
   `ConnectionStrings:Migrator`, verbindet sich die Org-Aufzählung als `wm_app`, findet **0**
   Organisationen und alle fünf Nachtjobs laufen leer — ohne Fehler, mit „0 Organisationen" im Log.
7. **Meine eigenen früheren Korrekturen haben zwei neue Probleme erzeugt.** **Bestätigt.** Migration 049
   nahm eine bewusste Audit-Ausnahme aus 007 zurück, mit einer sachlich falschen Begründung (P-07);
   und der F12-Fix in Phase 5 lässt jede Rolle über das Anlagen-Löschen die Vertrags-Abdeckung
   hart entfernen. Beides zeigt: eine Korrektur ohne Prüfung der Migrationskette bzw. der
   Rollengrenze ist keine Verbesserung.

---

## 5. Ausbaubedarf — priorisiert

| # | Was | Warum jetzt | Aufwand |
|---|---|---|---|
| 1 | **Passwort-Wiederherstellung** (Admin-Reset in der UI + „Passwort vergessen" per Mail-Token) | Ohne das ist ein echter Pilotbetrieb fahrlässig — Aussperrung ist unumkehrbar. | UI klein, Mail-Fluss mittel |
| 2 | **Idempotente Vertragsabrechnung** (`invoice.source_contract_id` + `billed_period_start`, Unique je Periode) | Verhindert doppelte Belastung echter Kunden (P-10). **Datenmodell-Änderung ⇒ Entscheidung nötig.** | mittel |
| 3 | **Pessimistische Sperre bei Belegzustandswechseln** (`FOR UPDATE` bzw. bedingtes UPDATE) | Schließt die Nummernkreis-Lücke (P-13) und den doppelten Lagerabgang. Braucht einen Rennen-Test, sonst wertlos. | mittel |
| 4 | **Ablauf + Widerruf für den Umtermin-Token** | Persistente Datenpreisgabe über weitergeleitete Mails beenden. | klein |
| 5 | **Startfehler statt Stillstand bei fehlender Migrator-Verbindung** + Alarm bei „0 Organisationen" | Ein stiller Totalausfall der Automatik ist schlimmer als ein lauter Absturz. | klein |
| 6 | **Rollen-Gate auf den Routen** (nicht nur im Menü) + 404-Seite | Saubere Sperre statt Backend-403 im UI; Tippfehler-URLs abfangen. | klein |
| 7 | **Empfängerprüfung beim Beleg-Mailversand** | Heute ist `to` frei wählbar — die Installation ist als authentifizierter Mail-Relay nutzbar. Hängt an der Produktfrage „offene Selbstregistrierung?". | klein, aber Entscheidung nötig |
| 8 | **Fehlende Fremdschlüssel-Indizes nachziehen** (~12 Stück, u. a. `invoice.customer_id`, `service_contract.customer_id`) | Heute unkritisch bei Betriebsgröße; wird beim Wachsen zum Problem. | klein |

---

## 6. Was ich NICHT geprüft habe (Ehrlichkeit über den Umfang)

- **Backup-/Restore-/PITR-Drills nicht real ausgeführt.** Die Skripte habe ich gelesen und für
  plausibel befunden — **Glaube ich**, nicht bestätigt. Ein echter Restore-Durchlauf braucht Docker
  und war nicht Teil dieses Laufs.
- **Nebenläufigkeit nicht real erzeugt.** P-10 und P-13 sind aus dem Code abgeleitet
  (**Glaube ich**), nicht durch parallele Requests reproduziert.
- **Native App (Capacitor) nicht gebaut oder auf einem Gerät getestet.** **Weiß ich nicht**, ob die
  iOS-/Android-Pfade aktuell durchlaufen.
- **Lasttest/Performance:** nicht durchgeführt. Aussagen zu Indizes sind analytisch, nicht gemessen.
- **Keine Prüfung der Rechtstexte auf inhaltliche Richtigkeit.** **Ich bin kein Anwalt** — die
  DSGVO-Mechanik habe ich technisch geprüft, nicht juristisch bewertet.
