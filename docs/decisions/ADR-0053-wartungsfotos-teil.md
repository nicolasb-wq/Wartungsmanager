# ADR-0053: Fotos vor Ort der Wartung/dem Teil zuordnen (Etappe ⑤)

Status: akzeptiert (2026-07-22, Nutzerwahl „Teil = Prüfpunkt ODER frei" + „Fotos auch ohne Teil").
Bezug: Migration 031, `Domain/Maintenance/Protocol.cs` (ProtocolPhoto += ProtocolId/PartLabel),
`Infrastructure/Repositories/ProtocolRepository.cs`, `Api/Protocols/ProtocolEndpoints.cs`,
Frontend `components/WartungsFotos.tsx` (+ `pages/Protokoll.tsx`), `api/mockProtocols.ts`,
`api/http/httpApis.ts`. Erweitert die Foto-Pipeline (ADR-0022/025) von „nur Mangelfoto am
Prüfpunkt" auf allgemeine Dokumentationsfotos der Wartung.

## Kontext
Der Techniker soll vor Ort Fotos machen und sie **Kunde / Wartung / Teil** zuordnen. Kunde
und Wartung ergeben sich bereits aus dem Protokoll (Protokoll→Aufgabe→…→Kunde). Fotos gab
es aber nur als **Mangelfoto an einem Prüfpunkt** — kein allgemeines Dokumentationsfoto und
keines OHNE Prüfpunkt. „Teil" war zu klären (Nutzerwahl: **Prüfpunkt ODER freier Text**,
und **Fotos auch ohne Teil**).

## Entscheidung
`protocol_photo` (bisher nur `protocol_item_id`) bekommt:
- **`protocol_id`** (NOT NULL, Backfill aus dem Prüfpunkt) — die Wartung DIREKT, nötig für
  Fotos ohne Prüfpunkt.
- **`part_label`** (text) — freie Teil-Bezeichnung.

Ein Foto der Wartung kann damit:
- an einen **Prüfpunkt** (Teil aus der Checkliste) hängen (`protocol_item_id`), ODER
- ein **freies Teil** tragen (`part_label`), ODER
- **kein Teil** (nur die Wartung).

Neue Endpunkte (authentifiziert, Feldarbeit): `POST /protocols/{id}/photos` (multipart:
file + optional `itemId`/`partLabel`), `GET /protocols/{id}/photos`, `GET …/{photoId}`,
`DELETE …/{photoId}`. 5-MB-Deckel, nur Bilder. Die bestehenden Mangelfoto-Endpunkte je
Prüfpunkt bleiben unverändert (setzen jetzt zusätzlich `protocol_id`).

**Freeze-Trigger (025/026) auf `protocol_id` umgestellt**, damit auch item-lose Fotos nach
Abschluss eingefroren sind — der DSGVO-Bypass (`anonymizing_bypass`) BLEIBT erhalten.
**Anonymisierung (026/027) angepasst:** Fotos werden jetzt je Wartung gelöscht
(`protocol_id`) statt je Prüfpunkt — so verschwinden bei „Recht auf Vergessenwerden" auch
Dokumentationsfotos ohne Teil (können PII enthalten). Die Audit-Redaktion (027) bleibt.

## Begründung
- **Wiederverwendung statt Parallelmodell.** Dieselbe binäre Blob-Tabelle + Freeze +
  DSGVO-Löschung deckt Mangel- UND Dokumentationsfotos ab; kein zweiter Fotospeicher.
- **`protocol_id` NOT NULL** macht die Wartungszugehörigkeit (und damit Freeze/Löschung)
  für JEDES Foto eindeutig — inklusive der neuen item-losen. Der Trigger wird dadurch
  simpler und robuster (eine Quelle statt Umweg über den Prüfpunkt).
- **Prüfpunkt ODER freies Teil.** Die Checkliste liefert die üblichen Teile aus einer Liste;
  das Freitextfeld deckt Teile ab, die nicht auf der Checkliste stehen — beides je Foto.
- **DSGVO zuerst.** Weil Dokumentationsfotos PII (Gesichter, Adressen auf Displays) tragen
  können, wurde die Anonymisierung sofort auf „je Wartung löschen" umgestellt — sonst wäre
  ein Löschpfad übersehen worden (der Integrationstest deckte genau das auf).

## Konsequenzen / Grenzen (ehrlich)
- **Online-only in dieser Etappe.** Die Mangelfotos haben eine Offline-Warteschlange
  (IndexedDB-Blob + Outbox); die Wartungs-Dokumentationsfotos laden vorerst nur mit Netz
  hoch. Offline-Sync für sie ist eine Folge-Etappe (⑤b) — bewusst zurückgestellt, um die
  Etappe klein und die Offline-Schicht ungestört zu halten.
- Kein „Teil-Katalog" mit gepflegten Ersatzteilen — „Teil" ist der Prüfpunkt oder freier
  Text (Nutzerwahl „Start"). Ein echter Teile-Stamm wäre eine spätere Erweiterung.

## Test-Nachweis
- Integration (`ProtocolEndpointsTests`, +2): Foto ohne Teil / an Prüfpunkt / mit freiem
  Teil — Zuordnung + Auslieferung + Löschen + fremder Prüfpunkt ⇒ 404; Wartungs-Foto nach
  Abschluss ⇒ 409 (item-loser Freeze via protocol_id). `SchemaMappingTests` (neue Spalten
  gemappt). `GdprAnonymizeTests` (Freeze-Bypass + je-Wartung-Löschung + Audit-Redaktion
  weiter grün). → 198 Integration.
- Frontend: 2 Vitest (Mock-Parität: Zuordnung + Freeze) → 164 Vitest; Playwright-Smoke der
  „Fotos zur Wartung"-Sektion (Upload sichtbar); tsc+Build grün. Unit unverändert (214).
