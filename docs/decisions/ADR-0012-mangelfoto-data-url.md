# ADR-0012: Mangelfoto als Data-URL am Prüfpunkt persistieren

Status: akzeptiert (2026-07-18, Cross-Audit) · Bezug: Migration 021, ADR-0009

## Kontext
ADR-0009 (Unterschrift) hielt fest: „Fotos (potenziell groß, mehrere pro Mangel)
bleiben davon unberührt und sind weiterhin separate Arbeit." Der Cross-Audit
deckte auf, dass diese „separate Arbeit" **halbfertig** war und dabei aktiv Daten
verlor: Das Frontend erfasst bei einem Mangel ein Foto (`compressPhoto` →
JPEG-Data-URL), sendet es im Item-Patch als `defect.photoDataUrl`, und der
PDF-Renderer hat bereits einen Foto-Slot (`DefectView.Photos`, `ImageRef`). Aber:

- `ProtocolEndpoints.TryParsePatch` las das Feld nie aus,
- es gab keine DB-Spalte,
- `DefectDto` lieferte `photoDataUrl` **hart `null`**.

Im Mock-Modus funktionierte das Foto sichtbar (der Mock behält den Patch), im
Real-Modus wurde es nach dem Absenden **geräuschlos vernichtet** — genau die Art
Drift, die getrennte Test-Pfade (tsc + Mock-Vitest) nicht sehen. Der Frontend-Typ
und die UI versprachen ein funktionierendes Feature.

## Entscheidung
**Das Mangelfoto wird — analog zur Unterschrift (ADR-0009) — als Data-URL geführt
und in ZWEI Stationen persistiert:**

1. **Migration 021:** `protocol_item.defect_photo_data_url text` (Entwurf,
   draft-beschreibbar wie die übrigen Mangel-Entwurfsfelder aus Migration 012) und
   `defect.photo_data_url text` (der materialisierte Datensatz, den das PDF liest).
2. **Entwurf:** `TryParsePatch` liest `photoDataUrl` aus dem `defect`-Objekt (mit
   Größenlimit ~4 Mio Zeichen ⇒ 422), `PatchItemAsync` schreibt/**löscht** es am
   `protocol_item` mit (Löschen: `result` ≠ `defect` ⇒ `defect:null` ⇒ Feld null).
3. **Materialisierung:** Beim Abschluss kopiert `ProtocolEfAdapter.CompleteAsync`
   `defect_photo_data_url` in den neu angelegten `defect`-Datensatz.
4. **Anzeige:** `DefectDto` gibt das Foto zurück (statt null); das Protokoll zeigt
   es beim Wiedereinstieg (`<img>`), der PDF-Renderer füllt `DefectView.Photos`
   per `ParseDataUri` (derselbe Weg wie die Unterschrift).

## Begründung
- **Konsistenz zu ADR-0009:** Data-URL im Request, kein separater Upload-Endpoint,
  kein zweiter Schreibpfad. Der Mock tat das ohnehin schon — die Umsetzung
  schließt den Drift zwischen Mock und Backend.
- **Zwei Spalten (Entwurf + materialisiert), weil das Protokoll eingefroren wird:**
  Das Foto wird im Draft am `protocol_item` gesammelt (frei änderbar, bis der
  Freeze greift) und beim Abschluss EINMAL in den `defect`-Datensatz übernommen
  (den die Verkaufschancen/das PDF konsumieren). Dasselbe Muster wie bei den
  bestehenden Mangel-Entwurfsfeldern (012).
- **Größenlimit statt Objektspeicher:** Ein komprimiertes Foto (1600 px, JPEG q0.8)
  ist für ein MVP als Text-Data-URL vertretbar. Ein API-seitiges Roh-Längenlimit
  (~3 MB decodiert) verhindert DB-Bloat/DoS, analog zum Signatur-Deckel.

## Konsequenzen
- Ein Prüfpunkt trägt **ein** Foto (Frontend `photoDataUrl` singular); die PDF-
  `Photos` sind bereits als Liste ausgelegt (spätere Mehrfach-Fotos ohne
  Schema-Bruch möglich).
- Bewiesen (Integrationstest): Foto patchen → im `DefectDto` zurück (vorher null)
  → nach Abschluss am materialisierten `defect`-Datensatz. `SchemaMappingTest`
  bestätigt die EF↔DB-Spaltenabbildung.
- **Verkaufschancen zeigen einen `hasPhoto`-Indikator (📷 Foto), NICHT das volle
  Foto.** Das volle Foto je Zeile wäre für eine Triage-Liste zu schwer (1600-px-
  JPEG); es ist bereits im Protokoll und im PDF sichtbar. Der §7-`DefectDto` trägt
  daher nur ein Boolean (`d.PhotoDataUrl != null`, im Join berechnet), nicht die
  Data-URL — Liste bleibt leicht, Foto bleibt auffindbar.
- DSGVO-Betrachtung identisch zur Unterschrift (ADR-0009): personenbezogene
  Inhalte im Foto laufen über denselben Mandanten-/Backup-/RLS-Schutz; Ver-
  schlüsselung-at-rest bei Bedarf später, kein MVP-Blocker.
