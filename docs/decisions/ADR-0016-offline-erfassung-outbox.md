# ADR-0016: Offline-Erfassung per lokalem Store + Outbox

Status: akzeptiert (2026-07-21, Multi-Plattform Stufe 1.3) · Bezug: Stufe-0-Analyse (Offline = K.-o.-Kriterium), ADR-0009 (Freeze), lib/offlineProtocol.ts, lib/idb.ts

## Kontext
Die Zielgruppe (SHK-Monteure) arbeitet in Kellern/Technikräumen ohne stabiles
Netz. Die Stufe-0-Analyse zeigte: die Protokoll-Erfassung war **online-only** —
Autosave-PATCH nach jedem Punkt, bei Funkloch nur eine Fehlermeldung, die noch
nicht gePATCHten Punkte lebten ausschließlich im React-State und waren beim
Schließen der App verloren. Das ist ein Produkt-K.-o.

## Entscheidung
**Lokal-first mit Outbox** — eine mandanten-/auth-bewusste IndexedDB-Schicht,
NUR um den bereits (online) gestarteten Entwurf gelegt (`lib/offlineProtocol.ts`,
Dekorator über `protocolsApi`, aktiv nur auf der Protokoll-Seite):

1. **Jede Änderung wird ZUERST lokal** (IndexedDB, Store `protocols`) geschrieben
   und als Eintrag in die **Outbox** (Store `outbox`) gelegt; der Server-Write
   folgt best-effort. Patch je (Protokoll, Punkt) → derselbe Outbox-Schlüssel
   (lokales Last-Write-Wins); `patchItem` ist zustandssetzend ⇒ Replay idempotent.
2. **`get`** liefert online den Serverstand (und cacht ihn lokal), offline den
   lokalen Stand — plus die noch nicht synchronisierten Outbox-Patches drübergelegt.
3. **Sync** (`flush`, serialisiert als Kette) läuft bei Reconnect (`online`-Event),
   periodisch und nach jedem Write; Netzfehler → Eintrag bleibt, Retry später.
4. **Abschluss offline** wird gequeued (Unterschrift/Name sicher in der Outbox);
   die UI zeigt „Abschluss wartet auf Verbindung", der echte (eingefrorene,
   gehashte) Abschluss folgt beim Sync.
5. **Konflikt**: Der Server friert beim Abschluss ein (ADR-0009) und antwortet auf
   spätere Schreibversuche mit **409** — die Konflikt-Autorität. Der Sync verwirft
   solche Einträge und meldet es sichtbar.
6. **React Query** muss für die Offline-Query/-Mutations `networkMode: 'always'`
   setzen, sonst PAUSIERT es sie offline und die Offline-Schicht käme nie zum Zug.

## Begründung
- **Die Outbox IST die Datensicherheit:** Die Patch-/Complete-Payloads liegen
  durabel auf dem Gerät, überleben also App-/Tab-Schließen — nicht nur im RAM.
- **Nur der aktive Entwurf, bewusst:** Offline einen NEUEN Entwurf zu STARTEN
  bräuchte Offline-Checklisten (Template-Cache) — separates, späteres Inkrement.
  Der reale Ablauf (online starten, im Keller weiter erfassen) ist abgedeckt.
- **Keine Bibliothek:** Roh-IndexedDB (mit In-Memory-Fallback für Tests) passt zum
  Projekt-Minimalismus und gibt volle Kontrolle für den späteren Ausbau.

## Konsequenzen
- Bewiesen: **7 Unit-Tests** (reine Outbox-/Merge-/Flush-/Konflikt-Logik, In-Memory-
  Store) + **Browser-E2E** (`frontend/e2e/offline-e2e.mjs`): im Funkloch erfasste
  Punkte liegen in IndexedDB (überleben App-Schließen) und synchronisieren nach
  Reconnect an den Server. Offline-Banner sichtbar.
- **Bekannte Grenze (Stufe 2):** Ein voller **Reload** im Offline-Zustand loggt
  aus, weil der Token-Refresh Netz braucht (Stufe-0-Auth-Befund). Der Entwurf ist
  dabei NICHT verloren (Outbox), aber offline nach Reload nicht einsehbar, bis die
  App-taugliche Auth (Body-Refresh + sichere Token-Ablage) steht. Ebenso offen:
  Offline-Start, Offline-Browsen anderer Daten, Fotos als Blob statt data-URL.
