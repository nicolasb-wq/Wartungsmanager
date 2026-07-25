# ADR-0056: Nachrichten-Lesestand pro Nutzer (C1)

Status: akzeptiert (2026-07-23, Nutzerwahl „echte pro-Nutzer-Lesemarkierung" aus dem
Folge-Backlog). Bezug: Migration `032_technician_message_read.sql`,
`TechnicianMessage`/`TechnicianMessageRead`, `TechnicianMessageRepository`,
`TechnicianOverviewRepository`. Rein Backend — die API-Antworten (pro Nachricht `read`,
`/me/messages/unread-count`, Übersicht-`unreadCount`) bleiben **unverändert**, das Frontend
wird nicht angefasst.

## Kontext
Die Büro↔Techniker-Nachrichten (④b, ADR-0052) trugen den Lesestatus als EINE globale
Spalte `read_at` auf der Nachricht („von der Gegenseite gelesen"). Solange nur EIN Büro-
Nutzer existiert, passt das. Bei **mehreren Büro-Nutzern** im selben Verlauf quittiert der
Erste, der den Verlauf öffnet, ALLE Techniker-Nachrichten als gelesen — die anderen Büro-
Nutzer bekommen den „X neu"-Hinweis nie zu sehen. Das war der Punkt C1: **jeder soll seinen
eigenen „neu"-Zähler haben.**

## Entscheidung
Ein **Lesestand JE (Verlauf, Nutzer)** statt einer globalen Markierung — das übliche Chat-
Muster (Wasserstands-Zeitstempel, nicht eine Quittung je Nachricht):

- Neue Tabelle `technician_message_read (organization_id, technician_id, user_id,
  last_read_at)`, PK `(technician_id, user_id)`, RLS/Tenant-gebunden wie jede
  Mandanten-Tabelle. `last_read_at` = „dieser Nutzer hat diesen Verlauf bis hierher gelesen".
- **Ungelesen für einen Nutzer** = Nachrichten des Verlaufs, die NICHT von ihm stammen und
  NACH seinem `last_read_at` liegen (fehlt der Stand ⇒ alles ungelesen).
- **Lesen quittieren** (`MarkReadAsync`) = Upsert des eigenen `last_read_at` auf jetzt —
  betrifft nur den quittierenden Nutzer.
- **Büro-Badge je Techniker** (`UnreadFromTechniciansAsync(viewer)`) rechnet jetzt aus Sicht
  des aktuellen Büro-Nutzers; der Overview-Endpunkt reicht dazu die Nutzer-Id durch.
- **Pro-Nachricht-Häkchen** (`read` in der Sicht) = „irgendjemand außer dem Absender hat bis
  mindestens zu diesem Zeitpunkt gelesen" — deckt beide Richtungen mit einer Regel ab.
- Die globale Spalte `read_at` auf `technician_message` **entfällt** (DROP COLUMN); da sie der
  einzige Änderungsgrund war, wird zusätzlich das UPDATE-Recht auf `technician_message`
  entzogen (Verlauf ist ab jetzt reines Append; Lesestände liegen separat).

## Begründung
- **Korrektheit bei mehreren Büro-Nutzern** — der eigentliche Zweck von C1. Ein Wasserstand
  je Nutzer ist genau das, was „jeder hat seinen eigenen Zähler" bedeutet.
- **Wasserstand statt Quittung-je-Nachricht** — eine Zeile je (Verlauf, Nutzer) statt einer je
  (Nachricht, Nutzer). Leichter, skaliert mit der Nutzerzahl statt mit der Nachrichtenzahl,
  und die „ungelesen"-Frage ist ein simpler Zeitvergleich.
- **Keine API-Änderung** — die Antwortformen bleiben; nur ihre Bedeutung wird pro Nutzer
  korrekt. Deshalb kein Frontend-/Mock-Eingriff nötig.

## Konsequenzen / Grenzen (ehrlich)
- **Bestehende Lesestände gehen bei der Migration verloren** (die globale `read_at`-Spalte
  wird verworfen): direkt nach dem Update erscheint jeder Verlauf einmal als „ungelesen", bis
  ihn jeder Nutzer einmal öffnet. Für den lokalen/Pilot-Stand unkritisch.
- Das Pro-Nachricht-Häkchen bleibt bewusst grob („jemand hat gelesen", nicht „Person X hat
  gelesen") — der pro-Nutzer-Anspruch steckt im ZÄHLER (Badge), nicht in einer Leseliste je
  Nachricht. Eine echte „von wem gelesen"-Liste wäre ein weiterer Schritt (nicht angefragt).
- `MarkReadAsync` macht jetzt einen kleinen Schreibvorgang je Verlaufs-Öffnen (Upsert) — für
  diese Nutzungsmenge unkritisch.

## Test-Nachweis (real ausgeführt)
- **Integration** (`TechnicianMessageEndpointsTests`, +1): zwei Büro-Nutzer + ein Techniker;
  Techniker meldet sich → beide Büros sehen 1 neu; Büro A liest → **A 0, B weiterhin 1**
  (der Kern von C1); B liest → 0. Plus der bestehende ④b-Verlaufstest weiter grün.
- **Schema-Abgleich**: 21 erwartete Entities inkl. `technician_message_read`; EF↔DB-Spalten
  deckungsgleich (read_at aus Entity UND Tabelle entfernt).
- Voller Lauf: **199 Integration**, **214 Unit** grün; API-Build grün.
