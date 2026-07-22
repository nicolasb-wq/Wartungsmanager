# ADR-0052: Büro↔Techniker-Nachrichten (Etappe ④b)

Status: akzeptiert (2026-07-22, Nutzerwahl „beide Richtungen" + „Termin-Bezug optional").
Bezug: Migration 030, `Domain/Messaging/TechnicianMessage.cs`,
`Infrastructure/Repositories/TechnicianMessageRepository.cs`,
`Api/Technicians/TechnicianMessageEndpoints.cs`, `Api/Program.cs` (DI + Routen),
`TechnicianOverview.UnreadCount` (④a-Erweiterung), Frontend `pages/Techniker.tsx`
(Verlauf + Senden), `pages/Nachrichten.tsx` (Techniker-Sicht), `api/mockTechnicians.ts`,
`App.tsx` (tech-gated Nav). Zweite Teil-Etappe von ④; **erste neue Tabelle** der Vision.

## Kontext
Das Büro soll dem Techniker Hinweise schicken („Rechnung mitnehmen"), der Techniker soll
**antworten** können, und eine Nachricht darf **optional an einen Termin** hängen. Das ist
die erste echte Schema-Erweiterung dieser Vision (④a war reine Sicht) — vorab angekündigt.

## Entscheidung
Eine Tabelle `technician_message` (Migration 030), mandanten-/RLS-gebunden wie jede
Tenant-Tabelle. Ein **Verlauf je Techniker**, beide Richtungen:

- **Richtung abgeleitet, nicht gespeichert:** `sender_user_id == technician_id` ⇒ vom
  Techniker, sonst vom Büro. Spart eine redundante, driftbare Spalte.
- **`read_at`** = wann die Gegenseite den Verlauf gelesen hat. `MarkReadAsync(tech, viewer)`
  quittiert alle Nachrichten des Verlaufs, die NICHT vom Betrachter stammen — daraus
  ergeben sich „ungelesen"-Zähler in **beide** Richtungen (Büro-Badge in der Übersicht,
  Techniker-Badge über `/me/messages/unread-count`).
- **Optionaler Termin-Bezug** (`related_task_id`, FK). Beim Senden wird geprüft, dass der
  Termin in der eigenen Org **sichtbar** ist (Query-Filter/RLS) — sonst 422 (kein Fremd-Leak
  / FK-500). Der Verlauf zeigt dann „↪ Anlage — Kunde".
- **Endpunkte:** Büro (office-only) `GET/POST /technicians/{id}/messages` (GET quittiert die
  Techniker-Nachrichten); Techniker (self) `GET/POST /me/messages` + `/me/messages/unread-count`.
  Leerer Text ⇒ 422; fremder Techniker (andere Org) ⇒ 404.
- **Privilegien:** `GRANT SELECT, INSERT, UPDATE` (UPDATE nur für die Lese-Quittung), **kein
  DELETE** — der Verlauf bleibt nachvollziehbar.
- **Frontend:** Büro sendet aus der Techniker-Karte (Verlauf + optionaler Termin-Bezug aus
  den kommenden Terminen), „X neu"-Badge je Techniker. Techniker bekommt eine eigene, nur
  für die Rolle sichtbare Seite „Nachrichten".

## Begründung
- **Eine schlanke Tabelle statt Chat-Framework.** Ein Verlauf je Techniker deckt „beide
  Richtungen + optionaler Bezug" vollständig ab, ohne Threads/Kanäle zu erfinden.
- **Richtung + Lesestatus abgeleitet** halten das Schema klein und konsistent; keine zwei
  Wahrheiten (Spalte vs. Realität), die auseinanderlaufen können.
- **Termin-Sichtbarkeit vor Insert geprüft.** Ein FK allein würde eine fremde Task-Id
  akzeptieren (existiert ja) und wäre ein Leak; die Query-Filter-Prüfung schließt das aus.
- **Standard-Tenant-RLS reicht.** Anders als Feed/Portal ist dies authentifiziert — der
  Org-Scope kommt aus dem JWT; kein login-loses Sonder-Policy-Muster nötig.

## Konsequenzen / Grenzen (ehrlich)
- **`read_at` ist ein einzelner Zeitstempel je Nachricht** — bei MEHREREN Büro-Nutzern
  markiert der Erste „gelesen" für alle. Für den Pilotbetrieb (i. d. R. ein Büro) korrekt;
  eine pro-Nutzer-Lesespur wäre eine spätere Verfeinerung.
- Keine Push-Benachrichtigung/E-Mail bei neuer Nachricht — der Badge erscheint beim nächsten
  Laden. (Realtime/Push = spätere Etappe.)
- Keine Anhänge/Fotos in Nachrichten (⑤ bringt Fotos an anderer Stelle).

## Test-Nachweis
- Integration (`TechnicianMessageEndpointsTests`, 5): Verlauf beide Richtungen mit
  Lese-Quittung + „ungelesen"-Zähler beidseitig; Termin-Bezug gesetzt / unbekannter ⇒ 422;
  leerer Text ⇒ 422; fremder Techniker (andere Org) ⇒ 404; `/me/messages` ohne Auth ⇒ 401.
  `SchemaMappingTests` auf 20 Entities erweitert (technician_message gemappt + Spalten-Abgleich).
  → 196 Integration.
- Frontend: Mock-Vitest (beide Richtungen, Lese-Quittung, Zähler, Termin-Bezug) → 162 Vitest;
  Playwright-Smoke des Büro-Chats (Badge, Verlauf, Senden), responsive-E2E grün, tsc+Build grün.
- Unit unverändert grün (214).
