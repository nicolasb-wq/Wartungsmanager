# ADR-0072: Auswertung — Umsatz nach Zahlungseingang, offene Posten netto

Status: akzeptiert (2026-07-25). Erweitert ADR-0065 (Auswertungen) um die Zahlungen aus ADR-0071.
Bezug (Backend): `Wm.Infrastructure/Repositories/ReportsRepository.cs`.
Bezug (Tests): `Wm.IntegrationTests/Api/ReportsEndpointsTests.cs`, `frontend/e2e/auswertung-e2e.mjs`.

## Kontext
Seit ADR-0071 gibt es echte Zahlungseingänge (auch Teilzahlungen). Die Jahres-Auswertung rechnete den
Umsatz aber noch am Rechnungs-STATUS fest (voller Bruttobetrag einer „bezahlt"-Rechnung im Monat des
Zahldatums) und die offenen Posten am vollen Bruttobetrag „gestellter" Rechnungen. Mit Teilzahlungen
stimmt beides nicht mehr: eine teilweise beglichene Rechnung erschien mit vollem Betrag als offen und
gar nicht als Umsatz.

## Entscheidung
- **Umsatz = tatsächlicher Zahlungseingang (Cash-Basis).** Summe der `invoice_payment`-Beträge nach
  `paid_on`; die Monatsreihe ebenso. Teilzahlungen zählen anteilig; unabhängig vom aktuellen
  Rechnungsstatus. (Das umfasst auch gezahlte Mahngebühren — es ist real eingegangenes Geld.)
- **Offene Posten netto.** Je gestellter Rechnung: Forderung (brutto + Mahngebühr) − eingegangene
  Zahlungen; nur der Rest zählt (und nur, wenn > 0). „Überfällig" analog. Damit ist die Auswertung
  konsistent zur Offene-Posten-Liste und den Dashboard-Kacheln.
- **Keine Datenmodell-Änderung** — reine Aggregation über die vorhandenen Belege/Zahlungen.

## Begründung
- **Cash-Basis** ist für einen kleinen SHK-Betrieb die intuitive Umsatzsicht („was ist reingekommen")
  und die einzige, die Teilzahlungen korrekt abbildet.
- **Eine Wahrheit:** offene Posten, Dashboard und Auswertung rechnen jetzt identisch (Forderung −
  bezahlt), statt an drei Stellen leicht unterschiedlich.

## Konsequenzen
- Der frühere Weg „als bezahlt markieren" ohne Zahlungssatz (Status direkt auf `paid`) fließt NICHT
  mehr in den Umsatz ein — Umsatz entsteht nur aus erfassten Zahlungen. Die Oberfläche bucht „bezahlt"
  ohnehin als Zahlung (ADR-0071); der reine Status-Endpoint bleibt für Sonderfälle bestehen, erzeugt
  aber keinen Umsatz.
- Keine Buchhaltungssicht (Soll/Ist, USt-Voranmeldung) — die Zahlen dienen dem betrieblichen Überblick.
- Der Demo-/Mock-Modus schätzt den Umsatz weiterhin aus bezahlten Rechnungen (die Mock-Listen führen
  keine Einzelzahlungen); im Echtbetrieb liefert der Server die zahlungsgenaue Zahl.
