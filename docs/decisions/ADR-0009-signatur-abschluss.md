# ADR-0009: Unterschrift als Data-URL im Abschluss-Request persistieren

Status: akzeptiert (2026-07-14, C5) · Bezug: Migration 015

## Kontext
Der Kernpfad („arbeitsfähig", NEXT.md C5) verlangt ein **signiertes** Protokoll
mit anschließendem PDF. Die Unterschrift wird mobil auf einem Canvas erfasst
(`UnterschriftCanvas`, PNG-Data-URL). Bis C5 gab es dafür weder eine Spalte noch
einen Endpoint: der B6-Kommentar sagte „Unterschriftsbild reist separat
(Upload)", das Bild landete faktisch nie in der DB und fehlte im PDF
(`Signature: null`). Für den E2E-Kernpfad ist die Unterschrift aber kein
Nachtrag, sondern Teil des Abschlusses.

Erschwernis: Das Protokoll wird beim Abschluss **eingefroren** (Freeze-Trigger
008/009 — jedes `UPDATE`/`DELETE` auf ein `completed`-Protokoll wirft P0001).
Ein nachträglicher Signatur-Upload nach dem Abschluss wäre also physisch
blockiert (dasselbe Problem, das bei C2 zur eigenen `protocol_pdf`-Tabelle
führte).

## Entscheidung
**Die Unterschrift reist als PNG-Data-URL im `complete`-Request und wird im
SELBEN atomaren `draft→completed`-UPDATE gespeichert.**

1. **Migration 015:** `protocol.signature_data_url text` (nullable).
2. **Ein Schreibvorgang:** `ProtocolEfAdapter.CompleteAsync` setzt
   `signature_data_url` in demselben `ExecuteUpdate`, das `status='completed'`
   setzt. Die `WHERE status='draft'`-Klausel bedeutet `OLD.status='draft'` ⇒ der
   Freeze-Trigger lässt genau diesen einen Übergang durch; danach ist auch die
   Unterschrift eingefroren (Revisionsschutz gilt fürs ganze Aggregat).
3. **„Kunde nicht anwesend" verwirft die Signatur:** Der
   `ProtocolCompletionService` speichert die Signatur nur bei Anwesenheit
   (`customerAbsent ? null : signature`) — Parität zum Mock und zum PDF-Renderer.
4. **PDF:** `ProtocolPdfService` zerlegt die Data-URL in `ImageRef(mime, bytes)`
   und rendert sie in den Unterschriftsblock; Unparsbares ⇒ kein Bild statt
   Render-Abbruch (das eingefrorene Protokoll bleibt abrufbar).

## Begründung
- **Kein separater Upload-Endpoint, kein zweiter Schreibpfad in ein frozen
  Aggregat.** Die Signatur gehört fachlich zum Abschluss („wer hat unterschrieben
  und womit") und wird deshalb transaktional mit ihm geschrieben.
- **Data-URL statt bytea+Upload:** Eine Signatur ist ein kleines PNG (~10 KB im
  E2E). Sie als Text im selben Request zu führen ist für ein MVP der einfachste
  drift-freie Weg — der Mock tat das ohnehin schon. Fotos (potenziell groß,
  mehrere pro Mangel) bleiben davon unberührt und sind weiterhin separate Arbeit.
- **Revisionssicherheit bleibt intakt:** kein Aufweichen des Freeze-Triggers;
  der einzige erlaubte Schreibzugriff ist der Abschluss selbst.

## Konsequenzen
- `CompleteRequest`, `IProtocolPort.CompleteAsync`, `ProtocolCompletionService`
  und `ProtocolDto` tragen die Signatur jetzt durch (Vertrag §6 erweitert,
  abwärtskompatibel: Feld nullable).
- Die Spalte ist unverschlüsselt; DSGVO-Betrachtung (Unterschrift = personen-
  bezogen) läuft über denselben Mandanten-/Backup-Schutz wie die übrigen
  Protokolldaten. Bei Bedarf später Verschlüsselung-at-rest — kein Blocker fürs MVP.
- Sehr große Signaturen sind durch den Renderer-Deckel (`MaxImageBytes` 2 MB)
  begrenzt; das Canvas liefert weit darunter.
