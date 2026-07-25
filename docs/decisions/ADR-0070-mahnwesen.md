# ADR-0070: Mahnwesen — manuell, mehrstufig, mit Mahngebühr

Status: akzeptiert (2026-07-25). Baut auf D2 (Rechnungen, ADR-0063), D2b (Rechnungs-PDF),
A2 (Beleg per E-Mail, ADR-0069) und D4 (Testmodus) auf.
Bezug (DB): `db/migrations/040_dunning.sql`.
Bezug (Backend): `Wm.Domain/Sales/Invoice.cs` (`Dunning` + Mahnfelder), `Wm.Domain/Identity/Organization.cs`
(`ReminderFeeCents`), `Wm.Infrastructure/Mail/InvoiceReminderService.cs`, `Wm.Api/Sales/InvoiceEndpoints.cs`
(POST `…/reminder`), `Wm.Infrastructure/Repositories/InvoiceRepository.cs` (Detail += Mahnstand),
`Wm.Infrastructure/Auth/CompanyProfileService.cs`/`Wm.Api/Users/CompanyEndpoints.cs` (Gebühr konfigurierbar).
Bezug (Frontend): `lib/dunning.ts`, `components/SendReminderDialog.tsx`, `pages/RechnungDetail.tsx`,
`pages/Einstellungen.tsx` (Mahngebühr), `api/types.ts` (`sendReminder`), http/mocks.

## Kontext
Rechnungen können überfällig werden (Status „gestellt", Fälligkeit überschritten). Der Betrieb will
säumige Kundschaft erinnern und mahnen — abgestuft und mit einer Mahngebühr, aber **kontrolliert**
(kein automatischer Versand ohne Zutun). PDF-Erzeugung (D2b), Mailversand mit Anhang und die
Testmodus-Umleitung an die Betriebsadresse (A2/D4) existieren bereits.

## Entscheidung
- **Auslösung manuell (Knopf).** Auf einer überfälligen Rechnung erscheint „<Stufe> senden". Es gibt
  bewusst **keinen Hintergrund-Job**, der ungefragt mahnt — der Betrieb entscheidet je Fall.
- **Mehrstufig mit Mahngebühr.** Vier Stufen: `0` nicht gemahnt · `1` Zahlungserinnerung · `2` 1. Mahnung
  · `3` 2. Mahnung. Jeder Klick eskaliert eine Stufe (gedeckelt bei 3). Die Mahngebühr ist
  **deterministisch aus der Stufe**: `max(0, Stufe-1) × Gebühr-je-Stufe` — die Zahlungserinnerung bleibt
  gebührenfrei, die 1. Mahnung kostet 1×, die 2. Mahnung 2×. Dadurch ist erneutes Senden derselben
  Stufe idempotent (keine doppelte Gebühr). Die reine Mathematik/Benennung liegt getrennt in
  `Dunning` (Domäne) und wird im Frontend (`lib/dunning.ts`) 1:1 gespiegelt — das Backend bleibt die
  maßgebliche Quelle.
- **Datenmodell (Migration 040).** `organization.reminder_fee_cents` (Gebühr je Stufe, Standard
  500 = 5,00 €). `invoice.reminder_level` (0–3), `invoice.last_reminded_on`, `invoice.reminder_fee_cents`
  (aktuell fällige Gebühr). Geld in ganzzahligen Cent. Kein separater Mahn-Verlauf als Tabelle — der
  einzelne Versand wird übers **Audit-Protokoll** (`invoice.reminded`) festgehalten (wie A2).
- **Versand wiederverwendet A2.** `InvoiceReminderService` validiert (gestellt + überfällig), berechnet
  Stufe/Gebühr und delegiert den eigentlichen Versand an den `DocumentMailService` (Empfänger-Auflösung,
  **Testmodus-Umleitung** an die Betriebsadresse, **Rechnungs-PDF im Anhang**). Der Mahnstand wird
  **erst nach erfolgreichem Versand** fortgeführt — fehlt der Empfänger, bleibt die Stufe unverändert
  (erneut versuchbar). Kein separates „Mahn-PDF": angehängt wird die Rechnung; Mahnstufe, Gebühr und
  Gesamtforderung stehen im (bearbeitbaren) Mailtext.
- **E-Mail vor dem Senden bearbeitbar.** Betreff/Text werden je Stufe aus Belegnummer, Betriebsname und
  den Beträgen vorbelegt (`lib/dunning.ts`) und im Panel editiert; die Beträge (Rechnungsbetrag +
  Mahngebühr = Gesamtforderung) werden authoritativ vom Backend berechnet und im Dialog angezeigt.
- **Endpoint** `POST /api/v1/invoices/{id}/reminder` (office-only). Nicht gestellt / nicht überfällig ⇒
  `409`; kein Empfänger ⇒ `422`. Gebühr-Konfiguration im bestehenden Betriebsprofil (admin-only).

## Begründung
- **Manuell** passt zur Betriebsgröße und vermeidet peinliche Fehlmahnungen (Zahlung überschnitten,
  Sonderabsprache) — der Mensch bleibt in der Schleife.
- **Deterministische Gebühr aus der Stufe** ist einfach testbar und macht Wiederholungen ungefährlich,
  statt bei jedem Klick zu addieren.
- **Wiederverwendung** von PDF-Service, Mailtransport und Testmodus statt Parallelweg; **Audit statt
  neuer Tabelle** wie in A2.
- **Persistieren erst nach Versand** verhindert „Stufe hochgezählt, aber keine Mail raus".

## Konsequenzen
- Der Mahnstand (Stufe, Datum, Gebühr) ist auf der Rechnung sichtbar; die 2. Mahnung ist die letzte
  Eskalationsstufe (kein Inkasso/Mahnbescheid in der App).
- **Ich bin kein Anwalt:** Zulässigkeit/Höhe von Mahngebühren und etwaige Verzugszinsen sind eine
  fachliche/rechtliche Entscheidung des Betriebs. Die App setzt nur eine **konfigurierbare, gebührenfrei
  startende** Gebühr und berechnet keine Verzugszinsen.
- Ohne konfigurierten SMTP-Server läuft der Versand über den Logging-Fallback bzw. im Testmodus an die
  Betriebsadresse — für echten Kundenversand ist die Mail-Konfiguration nötig (wie B8/A2).

## Alternativen (verworfen)
- **Automatisches Mahnen per Job** (Vorlauf wie bei Wartungserinnerungen): zu riskant ohne Freigabe;
  später als Opt-in denkbar.
- **Eigenes Mahn-PDF je Stufe**: Mehraufwand ohne klaren Mehrwert für die Betriebsgröße — die Rechnung
  im Anhang plus Mahntext im Body genügt. Nachrüstbar.
- **Mahn-Verlauf als eigene Tabelle**: Overhead; „wann welche Stufe" beantwortet das Audit-Protokoll.
