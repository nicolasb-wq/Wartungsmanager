# ADR-0025: DSGVO-Löschung per Anonymisierung (Recht auf Vergessenwerden)

Status: akzeptiert (2026-07-22, Nutzerentscheidung „Anonymisieren").
Bezug: Migration `026_gdpr_anonymize.sql`; `CustomerRepository.AnonymizeAsync`;
`CustomerEndpoints` (`POST /customers/{id}/anonymize`, admin-only, auditiert);
Frontend `KundenDetail.tsx` (Gefahrenzone), `types.ts`/`httpApis.ts`/`mockStore.ts`.
Tests: `GdprAnonymizeTests.cs`, `db/tests/gdpr_anonymize_test.sql`,
`mockStore.test.ts`. Berührt die Freeze-Trigger aus 008/009/025.

## Kontext
Betroffene haben ein Recht auf Löschung (Art. 17 DSGVO). Zugleich fordert das
Fachrecht Revisionssicherheit: ein abgeschlossenes Wartungsprotokoll ist bei uns
per Freeze-Trigger (008/009/025) gegen UPDATE/DELETE gesperrt — genau die Tabellen
(Unterschrift, Fotos, Freitexte) enthalten aber personenbezogene Daten. Ein hartes
`DELETE` des Kunden würde außerdem die Aufbewahrungs-/Nachweiskette und FKs zerreißen.

Zwei Wege standen zur Wahl:
- **Hartes Löschen** (Zeilen physisch weg) — kollidiert mit Aufbewahrung/Freeze,
  reißt Struktur + Audit-Spur.
- **Anonymisieren** (PII überschreiben/entfernen, Struktur + Zeitpunkte + Audit
  bleiben) — Nutzerentscheidung.

## Entscheidung
Eine `SECURITY DEFINER`-Funktion `anonymize_customer(uuid)` (Owner `wm_migrator`)
überschreibt/entfernt ALLE PII entlang der Kette Kunde→Objekt→Anlage→Plan→Aufgabe→
Protokoll:
- Fotos (`protocol_photo`) und gerendertes PDF (`protocol_pdf`) werden gelöscht.
- Protokoll-Unterschrift (`signer_name`, `signature_data_url`) → NULL;
  Prüfpunkt-Freitexte (`note`, `defect_description`) → NULL; `defect.description`
  → `'(anonymisiert)'`.
- Objekt-Adresse + Zugangswissen (`property.*`, inkl. `lat/lon`) → NULL.
- Versandjournal (`notification.recipient_email`) → `'(anonymisiert)'`.
- Kunde: `display_name = 'Gelöschter Kunde'`, Kontaktdaten → NULL, Consent aus,
  `deleted_at` gesetzt (Soft-Delete bleibt bestehen).
Rückgabe `true` bei Erfolg, `false` wenn kein Kunde sichtbar ist (⇒ 404).

**Eng begrenzter Freeze-Bypass.** Die drei Freeze-Trigger bekommen den Zusatz
`… AND NOT anonymizing_bypass()`. `anonymizing_bypass()` ist NUR wahr, wenn
`current_setting('app.anonymizing') = 'on'` UND `current_user = 'wm_migrator'`.
Beides trifft ausschließlich INNERHALB der DEFINER-Funktion zu; das Flag wird dort
LOCAL gesetzt und am Ende sofort wieder auf `off` gestellt (Fenster minimal).

Der Endpoint ist **admin-gated** (schärfer als das office-Soft-Delete) und
**auditiert** — die Anonymisierung selbst bleibt als Verarbeitungsnachweis stehen.

## Begründung
- **Tenant-Sicherheit bleibt:** Die Funktion läuft in der org-gescopeten
  Transaktion der App-Rolle; RLS ist FORCE + `app.current_org` aus dem äußeren
  `wm_app`-Kontext ⇒ ein `SELECT 1 FROM customer` sieht nur die eigene Org. Fremde
  Org ⇒ nicht sichtbar ⇒ `false` ⇒ 404 (per SQL-Test G4 + Integrationstest belegt).
- **Verteidigung in der Tiefe bleibt:** Die App-Rolle `wm_app` kann den Freeze
  NICHT umgehen — selbst wenn sie `app.anonymizing='on'` selbst setzt, ist ihr
  `current_user` `wm_app`, nie `wm_migrator` ⇒ kein Bypass (SQL-Test G1). Nur der
  DEFINER-Kontext trägt den Bypass, nicht das GRANT auf die App.
- **Revisionssicherheit bleibt:** Nach der Anonymisierung ist das Bypass-Fenster
  zu; der Freeze gilt unverändert weiter — ein normaler App-Schreibversuch auf das
  Protokoll ergibt wieder 409 (SQL-Test G3 + Integrationstest).
- **Kein hartes DELETE des Kunden:** FKs, Aufbewahrung und die Audit-Kette bleiben
  intakt; nur die personenbeziehbaren Feldinhalte verschwinden.

## Konsequenzen / Grenzen
- **Unwiderruflich.** Es gibt kein Undo; die UI verlangt eine ausdrückliche
  Bestätigung und ist bewusst NICHT offline-fähig (Online-Bestätigung erzwungen).
- **Restrisiko Alt-Audit-Freitexte.** Das Audit-Log ist append-only und wird NICHT
  angefasst (Integrität). Frühere `summary`-Texte KÖNNTEN historisch Namen
  enthalten; neue Audit-Zeilen vermeiden PII. Bewusst offener Punkt (siehe NEXT.md).
- **Ich bin kein Anwalt.** „Anonymisieren statt Löschen" ist ein verbreiteter,
  aber abwägungsbedürftiger Weg zwischen Art. 17 und gesetzlichen Aufbewahrungs-/
  Nachweispflichten. Ob die hier verbleibenden strukturellen Daten (Zeitpunkte,
  Prüfergebnis-Codes, Hash) im konkreten Fall als ausreichend anonymisiert bzw.
  aufbewahrungspflichtig gelten, ist juristisch zu prüfen — nicht durch diese ADR
  abschließend entschieden.

## Alternativen (verworfen)
- **Hartes DELETE:** reißt Freeze/Aufbewahrung/Audit; verworfen.
- **Bypass über ein GRANT/Flag an `wm_app`:** würde den Freeze für die gesamte
  App-Rolle brechbar machen; verworfen zugunsten des DEFINER-only-Bypasses.
- **Trigger komplett abschalten während der Löschung:** globaler Zustand, nicht
  transaktions-/rollenlokal — zu grob; verworfen.
