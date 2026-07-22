# ADR-0022: Mangelfoto binär (Blob) statt Data-URL

Status: akzeptiert (2026-07-22) · Nutzerentscheidung „Ansatz B" · **kehrt ADR-0012 um** · Bezug: Migration 022, ADR-0006 (protocol_pdf-Ablage), ADR-0009 (Freeze)

## Kontext
ADR-0012 führte das Mangelfoto bewusst als **Data-URL** (Base64-Text) — im Item-
Patch, in einer Text-Spalte, kein separater Upload. Das funktioniert (auch offline:
das Foto reist in der Outbox mit), ist aber ~33 % größer als binär, hält große
Strings im RAM/der Outbox und bläht die Text-Spalte/JSON. Auf Nutzerwunsch (Ansatz B)
wird das Foto jetzt **binär** geführt.

## Entscheidung
Foto als **Bytes** in einer eigenen Tabelle `protocol_photo` (bytea, mandanten-/RLS-
gebunden, vom Backup/DR abgedeckt — dasselbe Muster wie `protocol_pdf`/ADR-0006).
Prüfpunkt (Entwurf) und materialisierter Defect referenzieren die Foto-Zeile per FK.

1. **Migration 022:** `protocol_photo(id, organization_id, bytes, content_type, …)`
   + `protocol_item.defect_photo_id` (Entwurf) + `defect.photo_id` (materialisiert).
2. **Upload** `POST /protocols/{id}/items/{itemId}/photo` (multipart): speichert die
   Bytes und setzt die Item-Ref — beides in EINER Transaktion (Foto zuerst, dann die
   Ref: die Relation ist in EF NICHT modelliert, sonst liefe die Item-UPDATE vor dem
   Foto-INSERT → FK-Fehler). Feldarbeit (kein Büro-Gate). Draft-only: nach dem Freeze
   wirft der Trigger → **409** (wie beim Patch). Größendeckel 5 MB; nur `image/*`.
3. **Auslieferung** `GET /protocols/{id}/items/{itemId}/photo`: Bytes + Content-Type
   (404 wenn keins). Der Client zeigt das Bild vom Endpoint (Object-URL).
4. **Anzeige-Indikator:** `DefectDto.HasPhoto` (Binär-Ref ODER Alt-Data-URL vorhanden).
5. **Materialisierung** beim Abschluss: `defect.photo_id := protocol_item.defect_photo_id`.
6. **PDF:** `PhotoOf` bevorzugt die Bytes (`photo_id`), sonst den Alt-Weg (`ParseDataUri`).

## ADDITIV / Übergang
Die alten data_url-Spalten (021) **bleiben** vorerst: Backend liest binär bevorzugt,
sonst data_url; die `PhotoDataUrl`-DTO-Felder bleiben befüllt. So ist jeder Commit
grün und Alt-Fotos rendern weiter. **Layer 2** stellt den Client auf den Binär-Upload
um, **Layer 3** die Offline-Upload-Queue; ein späterer Cleanup entfernt die data_url-
Spalten, wenn kein Client sie mehr schreibt.

## Begründung
- **Kein neuer Speichertyp:** `bytea` in eigener Tabelle ist exakt das bewährte
  `protocol_pdf`-Muster — RLS, Backup, DR-Drill decken es automatisch mit ab.
- **Zwei SaveChanges statt EF-Relation:** Die FK-Ordnung wird durch „Foto zuerst
  committen" garantiert; eine modellierte Navigation wäre mehr Kopplung ohne Nutzen.

## Konsequenzen
- **Bewiesen (Layer 1, Backend):** 2 Integrationstests (Upload → Byte-genaue
  Auslieferung → `hasPhoto` am Mangel → Mangel entfernt ⇒ Foto-Ref weg ⇒ 404; sowie
  Upload nach Abschluss ⇒ 409). Volle Suite grün: **148 Integration, 197 Unit, SQL-
  Suiten**; `SchemaMappingTests` auf 19 Entities aktualisiert.
- **Offen (Layer 2/3):** Frontend-Umstellung (Blob-Capture + Upload + URL-Anzeige)
  und die Offline-Upload-Queue (Foto-Blob in IndexedDB, Upload beim Sync). Bis dahin
  bleibt der Alt-Data-URL-Weg funktionsfähig.
- **DSGVO:** unverändert zu ADR-0012/0009 — personenbezogene Bildinhalte über
  denselben Mandanten-/RLS-/Backup-Schutz; Verschlüsselung-at-rest bei Bedarf später.
