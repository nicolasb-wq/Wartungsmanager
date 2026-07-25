# ADR-0073: Rechnungs-CSV-Export für die Buchhaltung

Status: akzeptiert (2026-07-25). Baut auf D2 (Rechnungen), ADR-0071 (Zahlungen) und der bestehenden
CSV-Mechanik (AP 10.1, `CsvExport`) auf.
Bezug (Backend): `Wm.Domain/Sales/Export/InvoiceCsvExport.cs`, `Wm.Infrastructure/Repositories/
InvoiceRepository.cs` (`ForExportAsync`), `Wm.Api/Sales/InvoiceEndpoints.cs` (GET `/invoices/export.csv`).
Bezug (Frontend): `pages/Auswertungen.tsx` (Button), `api/types.ts`/http/mocks (`exportCsv`).

## Kontext
Der Betrieb gibt Rechnungsdaten an den Steuerberater / die Buchhaltung. Bisher gab es Rechnungen nur
einzeln als PDF. Gebraucht wird eine **tabellarische Gesamtübersicht** (je Jahr) mit Beträgen und
Zahlungsstand, die sich in Excel / Buchhaltungstools öffnen lässt.

## Entscheidung
- **Wiederverwendung der gehärteten CSV-Mechanik** (`CsvExport`): UTF-8-BOM, Semikolon + CRLF
  (deutsches Excel per Doppelklick), RFC-4180-Quoting, **Formel-Injection-Schutz** und Streaming.
  Ein eigener `InvoiceCsvExport` liefert Kopf + Zeilen; die Zahlen kommen fertig gerechnet aus dem
  Repository.
- **Spalten:** Rechnungsnr., Rechnungsdatum, Fällig am, Kunde, Netto, MwSt, Brutto, Mahngebühr,
  Bezahlt, Offen, Bezahlt am, Status. Beträge im **deutschen Format** (Komma, zwei Nachkommastellen),
  Datum `tt.MM.jjjj`, Status als deutsches Label.
- **Nur echte Belege** (gestellt/bezahlt/storniert) — **keine Entwürfe** (die haben weder Nummer noch
  Rechtsverbindlichkeit). Storno weist keinen offenen Betrag aus.
- **Beträge zahlungsgenau** (ADR-0071): Bezahlt = Summe der Zahlungen, Offen = Forderung (brutto +
  Mahngebühr) − bezahlt — konsistent zu Offene Posten und Auswertung.
- **Endpoint** `GET /api/v1/invoices/export.csv?year=` (office-only, streaming). Ohne `year` alle Jahre.
  Ausgelöst über den Button auf der Auswertungs-Seite (Jahr ist dort bereits gewählt).
- **Ein BOM:** der Endpoint schreibt kein separates Preamble — `CsvExport` setzt das BOM in Zeile 1
  (vermeidet das Doppel-BOM des älteren Kunden-Exports).

## Begründung
- **Eine Export-Mechanik** für Kunden und Rechnungen (inkl. Injection-Schutz) statt zweiter Weg.
- **Deutsches Format** öffnet sich beim Steuerberater ohne Import-Assistent.
- **Zahlungsgenau + keine Entwürfe** liefert eine Übersicht, die zur restlichen Finanzsicht passt.

## Konsequenzen
- Kein DATEV-/branchenspezifisches Format — eine allgemeine, gut lesbare CSV. Ein spezielles
  Buchhaltungsformat ließe sich später als zweiter Export ergänzen.
- Der Demo-/Mock-Modus erzeugt die CSV vereinfacht clientseitig; im Echtbetrieb streamt der Server.
