# ADR-0029: DSGVO-Auskunft / Datenexport (Art. 15)

Status: akzeptiert (2026-07-22).
Bezug: `GET /customers/{id}/export` (admin-gated, auditiert) in
`CustomerEndpoints.cs`; `CustomerRepository.ExportAsync` + Export-DTOs in
`CustomerExport.cs`; Frontend `KundenDetail.tsx` (Auskunft-Block), `types.ts`/
`httpApis.ts`/`mockStore.ts`. Tests: `GdprExportTests.cs`, `mockStore.test.ts`.
Gegenstück zur Löschung (ADR-0025).

## Kontext
Art. 15 DSGVO gibt Betroffenen ein Recht auf Auskunft über die zu ihrer Person
gespeicherten Daten (und eine Kopie davon). Bisher gab es nur die Löschung
(Anonymisierung, ADR-0025) — das Auskunftsrecht fehlte. Der Datenbestand eines
Kunden verteilt sich über dieselbe Kette wie bei der Anonymisierung
(Kunde→Objekt→Anlage→Plan→Aufgabe→Protokoll) plus das Versandjournal.

## Entscheidung
Ein **read-only** Endpoint `GET /customers/{id}/export` stellt den vollständigen
personenbezogenen Datenbestand als **herunterladbares JSON** zusammen:
- **Stammdaten** (Name, Kontakt, Adresse, Notizen, Consent + Zeitstempel, angelegt/
  gelöscht).
- **Objekte** je Kunde (Adresse, Zugangswissen, Geo) mit ihren **Anlagen**
  (Hersteller/Modell/Seriennummer/Einbaudatum).
- **Wartungshistorie**: je Protokoll Status/Zeitpunkte, Unterzeichner, ob eine
  Unterschrift vorliegt, Anlagen-Label und die Prüfpunkte (Ergebnis, Messwert,
  Freitext, Mangelbeschreibung, Foto-Anzahl).
- **Versandjournal**: Erinnerungen/Mails an den Kunden (Template, Empfänger, Status,
  Zeitpunkte).

`ExportAsync` sammelt alles in EINER org-gescopeten Transaktion (RLS) über wenige
gezielte Queries (kein tiefes EF-Include); `null` ⇒ Kunde unbekannt/fremde Org (404).
Der Endpoint ist **admin-gated** (wie die Anonymisierung — die Auskunft ist ein
voller PII-Dump) und **auditiert** (`customer.exported`), da die Auskunftserteilung
selbst eine protokollpflichtige Verarbeitung ist.

## Begründung
- **Symmetrie zur Löschung:** dieselbe Kette, dieselbe Rollen-/Audit-Politik — die
  beiden Betroffenenrechte (Art. 15 Auskunft, Art. 17 Löschung) sitzen konsistent
  nebeneinander.
- **RLS trägt die Mandantensicherheit:** die Queries laufen in der Org-Transaktion;
  eine fremde Org sieht den Kunden nicht ⇒ 404 (per `GdprExportTests` belegt).
- **JSON statt PDF:** maschinenlesbar und vollständig (Art. 15 Abs. 3 „Kopie"). Eine
  hübsch gesetzte PDF-Fassung wäre Kür — der Datenbestand ist im JSON vollständig.

## Konsequenzen / Grenzen
- **Binärdaten bewusst als Metadaten:** die Unterschrift wird als Vorhandensein-Flag
  (`hasSignature`) ausgewiesen, Fotos als Anzahl je Prüfpunkt — nicht als Roh-Bytes
  im Auskunfts-JSON. Grund: die Datei bleibt schlank/lesbar; die Binärartefakte
  (Unterschriftsbild, Fotos, gerendertes PDF) sind auf gesondertes Verlangen
  lieferbar. Bewusster MVP-Schnitt; erweiterbar, falls eine „vollständige Kopie inkl.
  Bilder" gefordert wird.
- **Ich bin kein Anwalt.** Ob der hier gelieferte Umfang eine „Kopie" i. S. v.
  Art. 15 Abs. 3 im konkreten Fall abschließend erfüllt (z. B. inkl. Unterschrifts-
  bild), ist eine juristische Bewertung — die technische Grundlage dafür ist gelegt.
- **Admin-only:** identisch zur Löschung; ein Techniker-Token wird mit 403 abgewiesen
  (per Test belegt). Falls Auskünfte künftig auch Büro/Dispo erteilen sollen, ist das
  eine bewusste spätere Rollen-Entscheidung.
