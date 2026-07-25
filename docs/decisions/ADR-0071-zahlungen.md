# ADR-0071: Zahlungen — Zahlungseingänge inkl. Teilzahlungen

Status: akzeptiert (2026-07-25). Baut auf D2 (Rechnungen, ADR-0063), dem Mahnwesen (ADR-0070) und
den Offenen Posten auf.
Bezug (DB): `db/migrations/041_invoice_payment.sql`.
Bezug (Backend): `Wm.Domain/Sales/Invoice.cs` (`InvoicePayment` + `InvoicePayments`), `Wm.Infrastructure/
Repositories/InvoiceRepository.cs` (AddPayment/DeletePayment/Reconcile, Detail += Zahlungen, OpenItems −
bezahlt), `Wm.Api/Sales/InvoiceEndpoints.cs` (POST/DELETE `…/payments`).
Bezug (Frontend): `components/ZahlungenSektion.tsx`, `pages/RechnungDetail.tsx`, `api/types.ts`
(`addPayment`/`deletePayment`), http/mocks.

## Kontext
Bisher war eine Rechnung nur „bezahlt" oder „unbezahlt" (Statuswechsel gestellt→bezahlt). Reale
Zahlungen kommen aber auch in Raten (Anzahlung, Restzahlung) und mit einem konkreten Zahlungsdatum.
Ohne erfasste Zahlungen sind „offen vs. bezahlt" und die Offenen Posten (inkl. Mahngebühr) nicht
centgenau.

## Entscheidung
- **Eigener Beleg-Nebenstrang statt Feld an der Rechnung.** Neue Tabelle `invoice_payment`
  (`amount_cents` > 0, `paid_on`, `note`) — je Rechnung beliebig viele (Teil-)Zahlungen. Die Rechnung
  selbst bleibt unverändert.
- **Abgeleitete Beträge, nicht gespeichert.** „Bezahlt" = Summe der Zahlungen; „Forderung" =
  Rechnungsbetrag (brutto) + fällige Mahngebühr (ADR-0070); „offen" = Forderung − bezahlt (nie negativ).
  Reine Mathematik in `InvoicePayments` (Domäne), unit-getestet.
- **Automatischer Status.** Deckt die Zahlungssumme die Forderung, wird die Rechnung automatisch
  „bezahlt" (Zahldatum = spätestes Zahlungsdatum). Wird eine Zahlung gelöscht (Korrektur) und die
  Summe unterschreitet die Forderung wieder, geht die Rechnung zurück auf „gestellt". Dieser
  Rück-Übergang läuft bewusst am Zustandsautomaten vorbei — es ist eine interne Berichtigung, kein
  nutzergetriebener Statuswechsel.
- **„Als bezahlt markieren" ⇒ Zahlung.** Der frühere Direkt-Statuswechsel gestellt→bezahlt entfällt in
  der Oberfläche; stattdessen bucht das Büro eine Zahlung über den offenen Restbetrag (ein Klick
  „Offenen Betrag" füllt ihn vor). So bleibt die Zahlungshistorie lückenlos.
- **Offene Posten & Detail.** Die Rechnungs-Detailsicht liefert `paidCents`/`openCents`/`payments`; die
  Offenen-Posten-Liste zieht bereits eingegangene Zahlungen vom offenen Betrag ab (teilbezahlte
  Rechnungen erscheinen mit reduziertem Betrag, vollständig bezahlte verschwinden).
- **Endpoints** `POST /invoices/{id}/payments` (Betrag, Datum optional ⇒ heute, Notiz) und
  `DELETE /invoices/{id}/payments/{paymentId}` (office-only), auditiert
  (`invoice.payment_added`/`invoice.payment_removed`). Entwurf/storniert ⇒ 409, Betrag ≤ 0 ⇒ 422.
- **Löschen erlaubt** (Korrektur von Fehleingaben), auditiert — Zahlungen sind kein fortlaufender
  Nummernkreis wie die Rechnung selbst.

## Begründung
- **Nebentabelle** bildet Teilzahlungen und mehrere Zahlungsdaten natürlich ab; ein einzelnes
  „bezahlt-Feld" könnte das nicht.
- **Abgeleitete Beträge** vermeiden Redundanz/Drift — es gibt genau eine Wahrheit (die Zahlungszeilen).
- **Auto-Status + `paid_on` aus der letzten Zahlung** hält Status, Offene Posten und Auswertungen
  konsistent, ohne doppelte Pflege.

## Konsequenzen
- Der Rechnungs-Status kann durch eine gelöschte Zahlung von „bezahlt" zurück auf „gestellt" wechseln
  (bewusste Korrektur). Stornierte/Entwurfs-Rechnungen nehmen keine Zahlungen an.
- Überzahlung ist möglich (Betrag frei), „offen" wird dann 0 (nicht negativ); ein Guthaben-/
  Erstattungs-Workflow ist bewusst NICHT enthalten (später nachrüstbar).
- Keine Buchhaltungs-Integration (DATEV o. ä.) — die Zahlungen dienen dem Überblick „offen/bezahlt",
  nicht der Finanzbuchhaltung.

## Alternativen (verworfen)
- **Nur ein `paid_cents`-Feld an der Rechnung**: kann Teilzahlungen mit Datum/Notiz nicht abbilden und
  driftet leicht.
- **Keine Automatik (Status stets manuell)**: doppelte Pflege, inkonsistente Offene Posten.
