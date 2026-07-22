# ADR-0042: DSGVO-Auskunft (Art. 15) auch als PDF

Status: akzeptiert (2026-07-22).
Bezug: `Crm/CustomerEndpoints.cs` (`GET /{id}/export.pdf`), neu
`Infrastructure/Pdf/CustomerExportHtmlDocument.cs`; wiederverwendet
`IProtocolPdfRenderer` (ADR-0006). Frontend: `KundenDetail.tsx`, `exportPdf`.
Ergänzt ADR-0029 (Auskunft als JSON).

## Kontext
Die DSGVO-Auskunft (Art. 15, ADR-0029) liefert bisher nur JSON. Maschinenlesbar ist gut
für Datenportabilität (Art. 20), aber Art. 15 verlangt eine für die betroffene Person
**verständliche** Form — ein JSON-Dump ist das für Laien nicht. Ein Betrieb, der einem
Kunden auf Anfrage seine gespeicherten Daten aushändigt, braucht ein lesbares, druckbares
Dokument.

## Entscheidung
Ein zweiter Endpoint `GET /customers/{id}/export.pdf` (admin-gated, auditiert) liefert
**dieselbe Datenbasis** wie der JSON-Export (`CustomerRepository.ExportAsync` → derselbe
`CustomerExport`-Graph), gerendert als menschenlesbares A4-PDF. Das Rendering läuft über
**dieselbe HTML→PDF-Brücke** wie das Protokoll-PDF (`IProtocolPdfRenderer`, headless
Chromium via Node) — kein zweiter Renderer. Eine neue reine HTML-Vorlage
`CustomerExportHtmlDocument` baut aus dem Export-Graph ein selbstständiges Dokument
(Stammdaten, Objekte/Anlagen, Wartungshistorie, Versandjournal). Der Betriebsname (der
Verantwortliche) kommt aus dem `/me`-Profil in den Kopf.

Im Frontend bietet die Kundenakte jetzt zwei Knöpfe: „Auskunft als PDF" (primär, zum
Aushändigen) und „Auskunft als JSON" (zur Weiterverarbeitung).

## Begründung
- **Gleiche Quelle, zwei Darstellungen.** JSON und PDF speisen sich aus demselben
  `ExportAsync` — es kann kein Auseinanderlaufen geben („das PDF zeigt etwas anderes als
  das JSON"). Nur die Darstellung unterscheidet sich.
- **Renderer wiederverwenden.** `IProtocolPdfRenderer` ist bereits generisch HTML→PDF; ihn
  erneut zu nutzen spart einen zweiten Chromium-Pfad und erbt dessen Härtung.
- **Sicherheit im Template.** Wie beim Protokoll-PDF wird **jeder** Nutzer-/Kundentext
  HTML-escaped (sonst wäre eine Notiz `<h1>BEZAHLT</h1>` eine Dokumentfälschung im
  rechtlich relevanten PDF). Der Export trägt **keine** Foto-Binärdaten (nur Foto-ZAHLEN),
  also keine `data:`-Bilder, kein Netz, kein SSRF im Render-Container.

## Konsequenzen / Grenzen
- **Kein Cache.** Anders als das Protokoll-PDF (das in `protocol_pdf` gecacht wird) wird
  die Auskunft bei jedem Abruf frisch gerendert — sie ist selten und muss den AKTUELLEN
  Stand zeigen; ein veralteter Cache wäre hier falsch.
- **Chromium nötig.** Der Endpoint braucht die Node/Chromium-Brücke (wie das Protokoll-
  PDF). In Umgebungen ohne Browser bleibt der JSON-Export die Alternative.
- **Ich bin kein Anwalt.** Ob PDF für die konkrete Auskunftserteilung genügt (Form,
  Identitätsprüfung des Anfragenden, Fristen), ist eine rechtliche Frage; die App liefert
  das Dokument, nicht den Prozess.
- **Bewiesen:**
  - Backend-Unit (rein, ohne DB): `CustomerExportHtmlDocumentTests` — alle Sektionen +
    Kern-PII im HTML, Foto als ZAHL (kein `<img>`/`data:image`), ESCAPING neutralisiert
    HTML in Freitext, keine externen Ressourcen/Skripte.
  - Backend-Integration (`GdprExportTests`): `export.pdf` liefert echtes `%PDF`
    (application/pdf, > 1 KB, gegen echtes Chromium), fremde Org ⇒ 404, Techniker ⇒ 403.
    173 Integrationstests grün.
  - Frontend: Mock-Parität (`exportPdf` liefert PDF-Blob, Unbekannt ⇒ Fehler), 139 Vitest,
    tsc + Build grün.
