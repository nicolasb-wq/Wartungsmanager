# ADR-0055: Wartungs-Dokumentationsfotos offline-fähig (Etappe ⑤b)

Status: akzeptiert (2026-07-23, Folgearbeit aus ADR-0053, die in ⑤ ausdrücklich als
online-only markiert war). Bezug: `frontend/src/lib/offlineProtocol.ts`,
`frontend/src/components/WartungsFotos.tsx`. Rein Frontend — kein Backend, kein Schema
(die Endpunkte aus ⑤ bleiben unverändert).

## Kontext
Die Wartungs-Dokumentationsfotos (⑤) liefen ONLINE-only: ein im Funkloch aufgenommenes
Foto wäre verloren gewesen. Die Mangelfotos (ADR-0022/025) sind längst offline-fähig —
Blob in IndexedDB + Outbox-Eintrag, Upload beim Reconnect. ⑤b zieht die Wartungsfotos auf
genau dieselbe Pipeline, damit auch sie den Verbindungsabriss überleben.

## Entscheidung
Den bestehenden Offline-Dekorator (`createOfflineProtocols`) um Wartungsfotos erweitern —
**dieselbe Mechanik wie die Mangelfotos**, kein zweiter Weg:
- Zwei neue Outbox-Arten `wphoto` (ausstehender Upload, mit optionalem `itemId`/`partLabel`)
  und `wphoto-delete` (offline angestoßene Löschung eines Server-Fotos). Der Blob liegt im
  **selben** `'photos'`-Store unter der stabilen lokalen Foto-Id (`${protocolId}:${photoId}`;
  Foto-Ids sind UUIDs ⇒ keine Kollision mit Mangelfotos).
- Vier Dekorator-Methoden `uploadWartungsPhoto` / `listWartungsPhotos` / `getWartungsPhoto` /
  `deleteWartungsPhoto`: Schreiben ZUERST lokal (Blob + Outbox), Server-Aufruf best-effort/
  beim Sync. `listWartungsPhotos` mischt Server-Fotos + ausstehende lokale − offline gelöschte;
  `getWartungsPhoto` liefert offline den lokalen Blob.
- **Positions-Reconciliation** (Offline-Start, ADR-0034): ein Wartungsfoto MIT Prüfpunkt-Bezug
  wird beim Sync von der lokalen auf die echte Server-Item-Id umgeschlüsselt (eigener Pass,
  weil `itemId` hier optional ist); Fotos ohne Teil brauchen keine Umschlüsselung.
- Die Sektion „Fotos zur Wartung" nutzt jetzt `offlineProtocols` statt `protocolsApi` direkt.
  Die Teil-Bezeichnung eines offline erfassten Fotos (das trägt noch kein Server-`itemLabel`)
  löst die Komponente lokal aus der Checkliste (`items`) auf: Prüfpunkt-Label → freies Teil
  → „Ohne Teil".

## Der eigentliche Fehler (ehrlich, weil er teuer war)
Der erste Wurf war offline **funktionslos**: das Foto landete nie in IndexedDB. Ursache war
NICHT die Offline-Schicht (die war korrekt), sondern **React Query v5**: dessen Default
`networkMode: 'online'` **pausiert Query UND Mutation, sobald `navigator.onLine === false`** —
die `mutationFn` läuft dann gar nicht erst. Der Rest des Projekts setzt an jeder offline-
fähigen Stelle bewusst `networkMode: 'always'` (Heute/Aufgaben/Protokoll/Kunden …); die neue
`WartungsFotos`-Komponente hatte es an der Query und den beiden Mutationen schlicht vergessen.
Fix: `networkMode: 'always'` an Liste, Upload- und Lösch-Mutation — dann übernimmt wieder die
Offline-Schicht (die selbst entscheidet, was lokal bleibt und was raus geht).

Nebenbefund: seit ⑤ trägt die Protokoll-Seite ZWEI Datei-Inputs (Mangel-Dialog +
Wartungsfoto). Die Mangelfoto-E2Es (`photo-e2e`, `offline-photo-e2e`) trafen `input[type=file]`
nicht mehr eindeutig ⇒ auf `[role=dialog] input[type=file]` eingeschränkt.

## Begründung
- **Eine Pipeline, nicht zwei.** Wartungsfotos erben die erprobte Blob/Outbox/Reconciliation-
  Mechanik der Mangelfotos 1:1 — gleiches Verhalten, gleiche Testmuster, nichts Neues zu
  begründen.
- **Kein Datenverlust im Funkloch** — genau der Zweck der Offline-Schicht, jetzt auch für die
  Dokumentationsfotos.

## Konsequenzen / Grenzen (ehrlich)
- **Keine Schema-/Backend-Änderung** — die ⑤-Endpunkte tragen alles; offline ist reine
  Client-Pufferung.
- Der Freeze-Konflikt bleibt die Autorität: lädt der Sync gegen ein bereits abgeschlossenes
  (eingefrorenes) Protokoll, antwortet der Server 409 ⇒ der Outbox-Eintrag wird verworfen und
  gemeldet (wie bei Patches/Mangelfotos).
- Wartungsfotos teilen sich den `'photos'`-Store mit den Mangelfotos (Foto-Ids sind UUIDs ⇒
  eindeutig); keine getrennte Ablage nötig.

## Test-Nachweis (real ausgeführt)
- **Vitest** (`offlineProtocol.test.ts`, +6): Offline-Round-Trip (lokal gehalten, in der Liste
  sichtbar, Reconnect lädt mit Teil-Zuordnung hoch), freies Teil ohne itemId, lokale Löschung
  vor Sync (nichts geht raus), Server-Foto offline löschen (Reconnect löscht wirklich), und
  Offline-Start-Reconciliation MIT/OHNE Teil (itemId → Server-Item-Id) → **175 Vitest** grün.
- **Playwright-E2E** `offline-wphoto-e2e.mjs` (neu, gegen echte DB + API): Foto im Funkloch
  aufnehmen ⇒ `wphoto`-Outbox-Eintrag + durabler Blob in IndexedDB; Reconnect ⇒ Server hat das
  Foto MIT Teil-Zuordnung, echtes Bild ausgeliefert → **GRÜN**. Die Mangelfoto-E2Es
  (`photo-e2e`, `offline-photo-e2e`) nach der Selektor-Einschränkung wieder **GRÜN**.
- tsc + Vite-Build grün.
