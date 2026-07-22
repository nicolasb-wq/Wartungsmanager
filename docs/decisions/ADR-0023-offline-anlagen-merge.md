# ADR-0023: Offline-Schreiben von Anlagen-Stammdaten (feldweiser Merge + Tombstones)

Status: akzeptiert (2026-07-22, Nutzerentscheidung „Voll offline-fähig — CRUD + Merge").
Bezug: kehrt ADR-0014 (Schreiben bleibt online) **für Anlagen** um; baut auf
ADR-0016 (Offline-Outbox) und ADR-0019 (Offline-Start-Reconciliation) auf.
Migration 024. Dateien: `Asset.cs`, `AssetEndpoints.cs`, `AssetsRepository.cs`,
`offlineAssets.ts`.

## Kontext
Bisher (ADR-0014) durften nur Außendienst-**Erfassungen** (Protokolle/Fotos) offline
laufen; Stammdaten-Schreiben blieb online (Büro/Dispo mit Netz). Anforderung jetzt:
Techniker sollen **Anlagen-Stammdaten auch offline anlegen, ändern und löschen**
können (Funkloch im Keller). Damit werden echte **Schreibkonflikte** möglich: zwei
Personen ändern dieselbe Anlage, während eine offline ist. Assets hatten bislang
**kein** `updated_at`, **kein** Konkurrenz-Token, **keinen** DELETE-Endpoint.

## Entscheidung
1. **Reversal nur für Assets, minimal-invasiv.** Objekte/Räume/Kunden/Protokolle
   bleiben wie gehabt. Auth/Mandantentrennung/RLS unverändert — der Offline-Weg
   nutzt exakt dieselben authentifizierten Endpoints; RLS greift im Replay genauso.
2. **Neue Spalten (Migration 024):** `asset.updated_at timestamptz NOT NULL DEFAULT
   now()` (im App-Code bei jedem Update gesetzt) und `asset.deleted_at timestamptz`
   (Tombstone, Soft-Delete wie `customer`). Teilindex auf aktive Zeilen.
3. **Feldweiser Merge (PATCH /api/v1/assets/{id}).** Der Client sendet NUR die
   geänderten Felder — je Feld den **Ausgangswert** (`base`, was er zuletzt sah) und
   den **neuen Wert** (`patch`) — plus `editedAt` (Zeitpunkt der Offline-Änderung).
   Server je geändertem Feld:
   - `aktuell == base` ⇒ Server hat dieses Feld NICHT angefasst ⇒ neuen Wert sauber
     übernehmen (disjunkte Feld-Edits mergen konfliktfrei).
   - `aktuell != base` ⇒ **echter Feldkonflikt** ⇒ Auflösung per **Last-Writer-Wins**
     (`editedAt > server.updated_at` ⇒ Client gewinnt, sonst Server) UND das Feld
     wird in `conflicts[]` gemeldet (nichts geht still verloren — die UI informiert).
4. **Tombstone-Löschung (DELETE /api/v1/assets/{id}?baseUpdatedAt=…).** Wurde die
   Anlage seit `baseUpdatedAt` serverseitig geändert ⇒ **409 Löschkonflikt** (nicht
   still eine neuere Version löschen — der Nutzer entscheidet neu). Sonst Soft-Delete.
   Listen/Reads blenden `deleted_at IS NOT NULL` aus.
5. **Offline-Outbox (`offlineAssets.ts`, IndexedDB-Store `assets`, DB_VERSION 3→4):**
   drei kinds `asset-create` / `asset-update` / `asset-delete`. Beim Sync zuerst die
   Creates (Server vergibt echte Id; Client-Id → Server-Id **Reconciliation** wie beim
   Offline-Protokoll-Start), dann Updates/Deletes ts-geordnet, auf die echte Id
   umgeschlüsselt. Netzfehler ⇒ Eintrag bleibt in der Outbox (Retry).

## Begründung
- **`base`-Wert je Feld = feldgenaue Version ohne Spalten-Historie.** So mergen
  disjunkte Edits (Büro ändert Standort, Technik ändert Seriennummer) konfliktfrei,
  und nur der ECHTE Fall „beide ändern dasselbe Feld" wird als Konflikt gemeldet —
  ohne pro Spalte einen Zeitstempel führen zu müssen.
- **LWW statt hartem 409 beim Update:** Ein Techniker vor Ort sieht die Realität; ihn
  bei jedem Feldkonflikt komplett abzuweisen wäre im Feld untauglich. Deshalb LWW +
  sichtbare Konfliktmeldung (Kompromiss aus „nichts verlieren" und „arbeitsfähig").
  Verworfen: hartes Server-Wins-409 auf Update (blockiert Feldarbeit).
- **Hartes 409 beim DELETE:** Löschen ist destruktiv und selten — hier ist die
  Rückfrage die sichere Wahl. Verworfen: LWW-Löschen (könnte eine gerade erst
  bearbeitete Anlage still entfernen).
- **Soft-Delete statt hartem DELETE:** bewahrt Referenzen (Wartungspläne/Protokolle
  verweisen auf Assets, FK `Restrict`), erlaubt Wiederherstellung, ist DSGVO-neutral
  (echte Löschung ist ein separater Prozess, Seq-5).
- Verworfen: **volle feldweise CRDT-/Merge-Historie** — Overkill für den seltenen
  Konfliktfall; `base`-Vergleich + LWW deckt die realen Fälle proportional ab.

## Konsequenzen
- Der bestehende `PUT /assets/{id}` (Voll-Replace) BLEIBT für den Online-Weg erhalten
  (abwärtskompatibel); PATCH ist der neue, merge- und offlinefähige Schreibweg.
- `AssetDto` trägt jetzt `updatedAt` (der Client braucht es als `base`-Referenz).
- **Bewiesen:** siehe NEXT.md-Eintrag (Backend-Integrationstests Merge/Konflikt-409/
  Delete-Konflikt, Vitest offlineAssets-Reconciliation, Browser-E2E offline-asset).
- **Offen (bewusst):** Kein feldweiser Zeitstempel (LWW nutzt Zeilen-`updated_at` als
  Tiebreak); Merge nur für Asset-Stammfelder, nicht für Beziehungen jenseits von
  room/category; Konflikt-Meldung informiert, ohne eine 3-Wege-Merge-UI anzubieten.
