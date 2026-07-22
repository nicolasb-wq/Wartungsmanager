# ADR-0030: Audit-PII-Restrisiko schließen (Redaktion bei DSGVO-Löschung)

Status: akzeptiert (2026-07-22). Schließt den in **ADR-0025** dokumentierten offenen
Punkt.
Bezug: Migration `027_gdpr_audit_redaction.sql` (UPDATE-Policy + erweiterte
`anonymize_customer`); präventive Summary-Änderungen in `ProtocolEndpoints.cs`
(`protocol.completed`) und `DefectEndpoints.cs` (`defect.status_changed`). Tests:
`GdprAnonymizeTests.cs` (Integration), `db/tests/gdpr_anonymize_test.sql` (G2/G5).

## Kontext
Das Audit-Log ist append-only (ADR-0018/Migration 018: `REVOKE UPDATE, DELETE FROM
wm_app`, dazu FORCE-RLS mit nur INSERT/SELECT-Policy). ADR-0025 hatte als bewussten
Restpunkt notiert: personenbezogene FREITEXTE in alten `audit_log.summary`-Zeilen
bleiben bei der Anonymisierung stehen. Zwei Quellen führten PII in Summaries:
- `protocol.completed`: „… unterschrieben von {Name}"
- `defect.status_changed`: „Verkaufschance ({Mangel-Freitext}) auf Status …" — der
  Freitext kann Namen enthalten („Riss bei Familie X").

## Entscheidung
Zweigleisig — Prävention + kontrollierte Redaktion:

1. **Präventiv: keine PII mehr in neue Summaries.** Beide Summaries referenzieren die
   Entität künftig nur noch über die `entity_id`, nicht über Freitext-PII:
   `protocol.completed` schreibt „unterschrieben" (ohne Namen — der steht ohnehin im
   Protokoll), `defect.status_changed` lässt die Mangel-Beschreibung weg.

2. **Reaktiv: Redaktion im Anonymisierungs-Fenster.** `anonymize_customer` (SECURITY
   DEFINER, Owner `wm_migrator`) redigiert zusätzlich die kundenbezogenen Audit-Zeilen
   — Kunde selbst, seine Protokolle und seine Mängel — indem der `summary` durch einen
   Platzhalter ersetzt wird. Ermöglicht durch eine neue UPDATE-Policy
   `audit_redact_on_anonymize`, die NUR greift, wenn
   `organization_id = app.current_org` UND `anonymizing_bypass()`
   (also `app.anonymizing='on'` UND `current_user='wm_migrator'`) — dasselbe eng
   begrenzte Fenster wie der Freeze-Bypass (026). **Struktur der Zeile bleibt**
   (action/entity/entity_id/created_at/user_id) — nur der personenbezogene Freitext
   verschwindet.

## Begründung
- **Integrität bleibt gewahrt.** Die App-Rolle `wm_app` kann das Audit-Log weiterhin
  NICHT ändern — ihr fehlt das UPDATE-Privileg UND `anonymizing_bypass()` ist für sie
  nie wahr (SQL-Test G5). Die Redaktion trägt allein die DEFINER-Funktion im
  Erasure-Kontext. „Wer/was/wann" bleibt unverändert nachweisbar; nur die Kopie des
  personenbezogenen Freitexts wird — wie vom Löschrecht gefordert — entfernt.
- **Erasure schlägt Retention nur punktuell.** Statt die ganze Zeile zu löschen (das
  bräche die Revisionskette) wird minimal-invasiv nur der Freitext ersetzt. Das ist
  der übliche Ausgleich zwischen Art. 17 und Nachweis-/Aufbewahrungspflicht.
- **Scoping über die vorhandene Kette.** Die Funktion kennt bereits die Protokoll-/
  Mangel-Ids des Kunden (`_protos`) — die Redaktion trifft exakt diese, eine Kontroll-
  Zeile fremder Entität bleibt unangetastet (Integrationstest + SQL-Test G2).

## Konsequenzen / Grenzen
- **Nur strukturell zuordenbare Zeilen.** Redigiert werden Audit-Zeilen mit
  `entity ∈ {customer, protocol, defect}` und passender `entity_id`. Sollte künftig
  ein Freitext PII eines Kunden OHNE solche Zuordnung enthalten, griffe die Redaktion
  nicht — deshalb ist die Prävention (1) die eigentliche Absicherung; (2) räumt den
  Altbestand der zuordenbaren Zeilen.
- **Ich bin kein Anwalt.** Ob eine Freitext-Redaktion (statt Zeilenlöschung) im
  Einzelfall als „Löschung" i. S. v. Art. 17 genügt, ist juristisch zu bewerten; die
  technische Grundlage (kein PII-Freitext mehr, Nachweiskette intakt) ist gelegt.
