# ADR-0051: Techniker-Übersicht fürs Büro (Etappe ④a)

Status: akzeptiert (2026-07-22). Bezug: `Domain/Maintenance/TechnicianWorkload.cs`,
`Infrastructure/Repositories/TechnicianOverviewRepository.cs`,
`Api/Technicians/TechnicianOverviewEndpoints.cs`, `Api/Program.cs` (DI + Route),
Frontend `pages/Techniker.tsx`, `api/mockTechnicians.ts`, `App.tsx` (Route + office-Nav).
Erste Teil-Etappe von ④ („Büro sieht seine Techniker"). ④b (Nachrichten) folgt separat.

## Kontext
Das Büro soll pro Techniker sehen: **Auslastung**, die **zugeordneten Kunden** und die
**vergangenen + kommenden Termine** — ein „Techniker"-Button, hinter dem eine Übersichts-
seite liegt. Rollenzugriff bleibt vorerst wie gewählt („alles lesend"); die Seite ist
aber eine **Büro-/Dispo-Funktion**, also office-only.

## Entscheidung
Read-only Aggregation, **ohne Schema-Änderung** (nutzt vorhandene Aufgaben/Kunden/Nutzer).
Die Zählregeln liegen zentral im Domänencode (`TechnicianWorkload.Compute`, wie
`WeeklyDigest.Compute`), nicht im SQL:

- **Endpoint** `GET /technicians/overview` (office-only) → je aktivem Techniker:
  `upcomingCount`, `next7Count`, `openCount`, `customers[]`, `upcoming[]`, `recentPast[]`.
- **Adapter** (`TechnicianOverviewRepository`) lädt im Tenant-Scope die aktiven Techniker
  und ihre zugewiesenen Aufgaben (grob vorgefiltert: **offen** ODER **Termin ≥ heute−30 Tage**),
  join zu Kunde/Anlage/Objekt; die Kategorisierung macht `Compute`.
- **Auslastungsanzeige** bewusst **relativ** (Balken = `upcomingCount / max über alle Techniker`),
  **ohne erfundene Kapazitätszahl** — ehrlich, solange keine Soll-Kapazität je Techniker
  gepflegt wird.
- **„Termin"** = Aufgabe mit `ScheduledStart`. Kommend = Start ≥ heute und Status
  scheduled/confirmed/in_progress; jüngst erledigt = Start < heute (begrenzt, absteigend).
  **Offen/Auslastung** zählt nicht-terminale Status (due/scheduled/confirmed/in_progress/
  postponed); Kunden = eindeutig aus diesen offenen Aufgaben.
- **Frontend:** Nav-Eintrag „Techniker" nur fürs Büro/Admin (`isOffice`); Seite mit Karten
  (Balken, Kunden-Chips, kommende/erledigte Termine). Die Bottom-Tab-Leiste bekam `min-w-0`,
  damit der zusätzliche Eintrag auf dem Handy nicht horizontal überläuft.

## Begründung
- **Keine neue Tabelle.** Alles steht schon in Aufgaben/Zuweisungen; ④a ist reine Sicht.
  Die erste echte Schema-Änderung dieser Vision kommt bewusst erst mit ④b (Nachrichten).
- **Zählregeln im Domänencode** = unit-testbar ohne DB und identisch zwischen Prod und Test;
  das SQL bleibt ein schlichter, org-gescopeter Grobfilter.
- **Relative Auslastung statt Fantasie-Kapazität.** Eine „75 %"-Anzeige ohne hinterlegte
  Soll-Kapazität wäre erfunden. Der relative Balken sagt ehrlich „wer hat am meisten offen",
  ohne etwas zu behaupten, das die Daten nicht hergeben. (Absolute Kapazität = spätere Etappe.)
- **office-only.** Auch wenn Techniker aktuell lesend alles dürfen: die Übersicht ist eine
  Dispo-Funktion; sie hinter `office` zu legen ist die richtige Default-Grenze.

## Konsequenzen / Grenzen (ehrlich)
- Kein „Kapazität überschritten"-Alarm — nur relative Last. Kommt, sobald je Techniker eine
  Wochen-Soll-Kapazität pflegbar ist.
- „Tag/Termin" nutzt den gespeicherten UTC-Zeitpunkt (keine TZ-Infra; wie Feed/③).
- Nachrichten ans Feld („Rechnung mitnehmen") sind **noch nicht** enthalten — das ist ④b
  (neue Tabelle `technician_message`), vorab angekündigt.

## Test-Nachweis
- Unit (`TechnicianWorkloadTests`, 4): kommend/next7/offen korrekt, Kunden eindeutig aus
  offenen, vergangene absteigend+begrenzt, strikte Zuordnung je Techniker, Leer-Fall. → 214 Unit.
- Integration (`TechnicianOverviewEndpointsTests`, 3): korrekte Aggregation über HTTP,
  strikt org-scoped (kein Leak), 401 ohne Auth. → 191 Integration.
- Frontend: 1 Vitest (Mock-Parität), Seite rendert im Mock-Preview (Playwright-Smoke),
  responsive-E2E grün (8. Tab kein Overflow), 161 Vitest, tsc+Build grün.
