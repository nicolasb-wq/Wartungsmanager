# ADR-0048: Staffel-Erinnerungen (einstellbare Vorlauf-Stufen)

Status: akzeptiert (2026-07-22, Nutzerwahl „pro Betrieb einstellbar").
Bezug: Migration 028, `Domain/Messaging/ReminderPlanner.cs`, `Mail/MailSenders.cs`,
`Adapters/MessagingEfAdapters.cs`, `Auth/OrgSettingsService.cs`,
`Api/Users/OrgSettingsEndpoints.cs`, `Einstellungen.tsx`, `lib/reminderLeadDays.ts`.
Löst den EINZELNEN Vorlauf aus B7/AP 6.2 (ein Reminder) ab.

## Kontext
Kunden bekamen bisher genau EINE Erinnerungsmail zu einem einstellbaren Vorlauf
(`reminder_lead_days`, Default 14). Gewünscht: mehrere Erinnerungen (z. B. eine Woche,
zwei Tage und einen Tag vorher), und der Betrieb soll die Stufen selbst festlegen können.

## Entscheidung
Der Vorlauf wird eine **Liste** von Tages-Stufen je Org (`reminder_lead_days_list int[]`,
Default `{7,2,1}`, Migration 028). Der Planer feuert je Stufe genau eine Mail:
- **Eigener Template-Name je Stufe** (`customer_reminder:7/2/1`). Der bestehende Dedup-
  Index `ux_notification_dedup (template, task, customer)` erlaubt damit automatisch drei
  Mails je Aufgabe — **kein Schema-/Index-Umbau**.
- **Aneinander grenzende Fenster:** Stufe N feuert, wenn heute in `[DueFrom−N, DueFrom−N_next)`
  liegt (N_next = nächstkleinere Stufe; letzte endet bei DueFrom). Dadurch geht pro Lauf
  **höchstens eine Stufe** je Aufgabe raus (keine Bündelung, wenn mehrere Fenster offen
  wären), und ein verpasster Job-Tag wird nachgeholt.
- Die Mail-Vorlage leitet die Zeitangabe aus der Stufe ab („in einer Woche" / „übermorgen"
  / „morgen"). Der Grobfilter der Kandidaten nutzt `max(Liste)` als weitesten Horizont.

Die Org-Einstellung „Vorlauf" wird zur Liste (Eingabe „7, 2, 1"); Backend UND Frontend
normalisieren identisch: 1–5 Stufen, jede 1–90 Tage, eindeutig, absteigend. Die Alt-Spalte
`reminder_lead_days` bleibt physisch (kein destruktiver Schritt), wird aber nicht mehr genutzt.

## Begründung
- **Template-Name als Stufen-Schlüssel.** Der Dedup-Index trägt den Template-Namen bereits —
  je Stufe ein eigener Name gibt „drei Mails je Aufgabe, jede genau einmal" gratis, ohne
  neue Spalte/Migration am heißen Pfad.
- **Fenster-Logik statt Exakt-Tag.** Ein exakter „genau am Tag N"-Trigger verlöre die Mail,
  wenn der nächtliche Job einen Tag ausfällt. Die grenzenden Fenster holen nach und
  verhindern zugleich, dass bei spätem Lauf mehrere Stufen gebündelt rausgehen.
- **Gleiche Normalisierung beидseitig.** `OrgSettingsService.NormalizeLeadDays` (Backend)
  und `parseLeadDays` (Frontend) wenden dieselbe Regel an — kein Divergieren.

## Konsequenzen / Grenzen
- **Bereichs-CHECK in der App, nicht in der DB.** PostgreSQL erlaubt keine Subquery/unnest
  im CHECK; der Per-Element-Bereich (1..90) prüft die App-Schicht (Endpoint ⇒ 422), die DB
  nur Länge (1..5) + Non-NULL.
- **Alt-Spalte bleibt liegen.** `reminder_lead_days` wird nicht entfernt (append-only-
  Migrationen); sie ist funktionslos.
- **Kein Verschiebe-Link (noch).** Der „Termin verschieben"-Link in der Mail kommt in
  Etappe ②; die Vorlage ist darauf vorbereitet.
- **Bewiesen:** Unit — 3 neue Planer-Tests (Stufe an DueFrom−7 / nur 1-Tag an DueFrom−1 /
  alle drei über die Zeit mit Dedup je Stufe), 202 Unit gesamt. Integration — OrgSettings
  (Liste GET/PUT, Normalisierung, 422-Fälle), MessagingAdapter (Default {7,2,1}, Grobfilter
  über max), Audit + Reminder-Lauf grün, 176 Integration. Frontend — 8 Vitest
  (`parseLeadDays`), 156 Vitest gesamt, tsc + Build + axe-Pass grün.
