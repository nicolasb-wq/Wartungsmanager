# ADR-0074: Finanzsicht in der Kundenakte (Rechnungen + offener Saldo)

Status: akzeptiert (2026-07-25). Baut auf D2 (Rechnungen), ADR-0071 (Zahlungen) und den Offenen
Posten auf.
Bezug (Backend): `Wm.Infrastructure/Repositories/InvoiceRepository.cs` (`ByCustomerAsync`),
`Wm.Api/Sales/InvoiceEndpoints.cs` (GET `/invoices/by-customer/{id}`).
Bezug (Frontend): `pages/KundenDetail.tsx`, `api/types.ts`/http/mocks (`byCustomer`).

## Kontext
Der Finanzblock (Rechnungen, Mahnwesen, Zahlungen, Offene Posten) war org-weit, aber nicht in der
Kundenakte sichtbar. Beim Kunden fehlte die Antwort auf „Welche Rechnungen hat der, und was ist noch
offen?" — die häufigste Frage am Telefon.

## Entscheidung
- **Dedizierter Lese-Endpoint** `GET /api/v1/invoices/by-customer/{customerId}` (office-only): die
  Rechnungen des Kunden (neueste zuerst) + **offener Saldo** (davon überfällig). „Offen" je Rechnung =
  Forderung (brutto + Mahngebühr) − Zahlungen, aber nur bei gestellten Rechnungen (Entwurf/bezahlt/
  storniert = 0) — dieselbe Rechnung wie Offene Posten/Auswertung.
- **In der Kundenakte** (`KundenDetail`) als Abschnitt „Rechnungen" mit Saldo-Zeile und verlinkter
  Tabelle (Nr., Datum, Status, Brutto, Offen). Nur fürs Büro; leer ⇒ Abschnitt ausgeblendet.
- **Keine Datenmodell-Änderung** — reine Aggregation über vorhandene Rechnungen/Zahlungen.

## Begründung
- Ein **eigener, schmaler Endpoint** ist klarer als die allgemeine Rechnungsliste um einen
  Kundenfilter zu erweitern (die Liste liefert keinen Offen-Betrag/Saldo).
- **Konsistente Offen-Rechnung** über alle Finanzsichten (eine Wahrheit: Forderung − bezahlt).

## Konsequenzen
- Read-only: von der Kundenakte wird verlinkt (Rechnung öffnen zum Mahnen/Bezahlen), aber nicht direkt
  bearbeitet.
- Der offene Saldo ist ein Momentanwert; historische Salden werden nicht vorgehalten.
