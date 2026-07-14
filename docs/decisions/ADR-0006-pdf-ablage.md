# ADR-0006: PDF-Rendering (Playwright/Chromium) und -Ablage (bytea)

Status: akzeptiert (2026-07-13, C2) · Bezug: Migration 014, AP 8

## Kontext
Das abgeschlossene Wartungsprotokoll muss als PDF ausgeliefert werden
(Nachweis, Kunden-Mail, Archiv). `ProtocolHtmlDocument.Render` erzeugt bereits
das vollständige HTML (A4 via `@page`, Fußzeile mit SHA-256-Hash auf jeder
Seite, print-CSS, data:-URI-Bilder). Offen waren: (1) wie HTML→PDF, (2) wo das
PDF ablegen.

## Entscheidungen

### 1. Rendering: Playwright/Chromium über eine Node-Brücke
Chromium ist der einzige Renderer, der das print-CSS (`@page`, `position:fixed`-
Footer je Seite, Umlaute/€) originalgetreu umsetzt. Statt des .NET-Playwright-
Bindings (Versions-Matching-Risiko mit dem vorinstallierten Browser-Build) ruft
ein schlanker .NET-Adapter ein **Node-Skript** (`backend/tools/render-pdf.mjs`)
auf, das das vorhandene Node-Playwright nutzt — garantiert kompatibel mit dem
installierten Chromium. HTML/PDF reisen über Temp-Dateien (kein Binär-über-stdout).
Pfade (Node-Modules, Chromium, Skript) sind konfigurierbar (`Pdf:*`), mit
Umgebungs-Defaults. **Deploy-Konsequenz (Phase D):** Der API-Container braucht
Node + Playwright + Chromium.

### 2. Ablage: bytea in separater Tabelle `protocol_pdf`
- **bytea, nicht Object Storage** (für V1): kein zusätzlicher Infra-Baustein
  (S3/MinIO), transaktional, einfach zu sichern (pg_dump). Ein SHK-Betrieb
  erzeugt hunderte Protokolle/Jahr à ~50–150 KB — für PostgreSQL unkritisch.
  Migration zu Object Storage bleibt später möglich (Interface `IProtocolPdfStore`).
- **Separate Tabelle, NICHT Spalte an `protocol`**: Der Freeze-Trigger (008/009)
  blockt JEDES `UPDATE` auf ein abgeschlossenes Protokoll. Ein `pdf_bytes` an
  `protocol` ließe sich nach Abschluss nicht mehr befüllen. `protocol_pdf`
  (eigene Tabelle, kein Freeze) wird beim ersten PDF-Abruf befüllt.
- **Lazy + Cache**: `GET /protocols/{id}/pdf` rendert beim ersten Aufruf und
  speichert; weitere Aufrufe liefern das gespeicherte PDF. Das Protokoll ist
  eingefroren ⇒ das PDF ist deterministisch, der Cache nie stale.

## Konsequenzen
- Nur abgeschlossene Protokolle haben ein PDF (Draft ⇒ 409).
- `protocol_pdf` ist RLS-isoliert wie jede Mandanten-Tabelle.
- Der Renderer ist hinter `IProtocolPdfRenderer` gekapselt — Tests, die kein
  Chromium haben, können ihn faken; der echte Renderer wird im PDF-
  Integrationstest gegen echtes Chromium ausgeübt.
