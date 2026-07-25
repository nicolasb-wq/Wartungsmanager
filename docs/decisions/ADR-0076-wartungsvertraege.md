# ADR-0076: Wartungsverträge (Service-/Wartungsverträge mit wiederkehrender Abrechnung)

Status: akzeptiert (2026-07-25), in Umsetzung. Baut auf D2 (Rechnungen), D3 (Wartungspläne/Jobs) und
den Nummernkreisen an der `organization` auf.
Bezug (DB, P1): `db/migrations/042_service_contract.sql`.
Bezug (Domäne, P1): `Wm.Domain/Sales/ServiceContract.cs` (`ServiceContract`, `ContractStatus`,
`BillingInterval`, `ContractMath`, `ContractStateMachine`).

## Kontext
Der Betrieb schließt mit Kunden **Wartungsverträge**: wiederkehrende Wartung/Service über eine Laufzeit
gegen einen festen Preis, meist jährlich abgerechnet. Bisher gab es nur lose Wartungspläne je Anlage
(D3) und Einzelrechnungen — keinen kaufmännischen Vertrag mit Laufzeit, Preis und automatischer
Abrechnung. Orientierung: Field-Service-/SHK-Software (ServiceTitan/Jobber „Service Agreements",
pds/TAIFUN/Streit „Wartungsverträge") — Laufzeit, Kündigungsfrist, Auto-Verlängerung, automatische
Wartungs- und Rechnungserzeugung, Preisgleitklausel, wiederkehrender Umsatz (MRR/ARR).

## Entscheidung (Gesamtbild)
Ein **`service_contract`** je Kunde bündelt Laufzeit + Abrechnung; daraus entstehen automatisch die
fälligen Rechnungen (bestehender Rechnungs-/Zahlungs-Stack). Umsetzung in Bausteinen:
1. **Datenmodell + Mathematik** (dieses P1): Laufzeit als `term_months` (Jahre×12+Monate), Ende =
   Start + Laufzeit; Preis `price_cents` **je** `billing_interval` (monthly/quarterly/yearly);
   Verlängerung (`auto_renew`, `renew_term_months`) + `notice_period_days`. Reine Mathematik in
   `ContractMath` (unit-getestet), Zustandsautomat in `ContractStateMachine`.
2. Verwaltung + Lebenszyklus (Repo/Endpoints): Entwurf → **Aktiv** (Nummer, Start/Ende, erste
   Abrechnung) → **Gekündigt/Ausgelaufen**.
3. Automatische Rechnung (Job + „jetzt abrechnen") + Auto-Verlängerung.
4. Frontend (Liste/Detail, Kundenakte).
5.–10. PDF, MRR/ARR-Auswertung, Anlagen-Abdeckung + automatische Wartungspläne, Vertragsrabatt,
   Ablauf-Erinnerungen, Preisindexierung (eigene Migrationen/ADR-Ergänzungen).

### Grundsätze
- **Preis je Intervall**, nicht pro Jahr: `price_cents` ist der Betrag pro Abrechnung (Monats-/
  Quartals-/Jahresbetrag) — deckt „fester Jahres- ODER Monatspreis" ohne Sonderfall ab.
- **Fortlaufende Nummer erst bei „aktiv"** (`organization.next_contract_number`), wie Rechnung/Angebot.
- **Schnappschuss** von `tax_rate_percent`/`small_business` am Vertrag (spätere Org-Änderungen
  verändern laufende Verträge nicht).
- **Kein DELETE** (Belegkette) — „gekündigt" ist ein Status.
- Geld in ganzzahligen Cent; Summen über dieselbe `QuoteMath` wie Rechnung/Angebot.

## Begründung
- **Eigene Entität** statt Erweiterung der Wartungspläne: ein Vertrag ist kaufmännisch (Kunde, Laufzeit,
  Preis, Rechnung), ein Plan ist technisch (Anlage, Intervall, Aufgabe). Die Verbindung (P7) ist
  optional und gerichtet.
- **Wiederverwendung** des Rechnungs-/Zahlungs-Stacks für die Abrechnung statt Parallel-Buchhaltung.
- **Mathematik getrennt** (ContractMath) macht Laufzeit/Abrechnung ohne DB unit-testbar.

## Konsequenzen / offene Punkte
- **Ich bin kein Anwalt:** Auto-Verlängerung, Kündigungsfristen und (P10) Preisgleitklauseln sind
  rechtlich sensibel — hier konfigurierbar/transparent umgesetzt; die konkreten Klauseln muss der
  Betrieb fachlich absichern.
- Rabatt, Anlagen-Abdeckung und Indexierung kommen als eigene Migrationen in ihren Bausteinen
  (kein spekulatives Schema in P1).
