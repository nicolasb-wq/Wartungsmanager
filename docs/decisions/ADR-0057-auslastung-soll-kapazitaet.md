# ADR-0057: Auslastung gegen eine Soll-Kapazität (C2)

Status: akzeptiert (2026-07-23, Nutzerwahl: „Termine pro Woche" + „pro Techniker mit
Standardwert"). Bezug: Migration `033_weekly_capacity.sql`, `Organization`/`AppUser`,
`OrgSettingsService`/-Endpoint, `UserService`/-Endpoint, `TechnicianWorkload`,
`TechnicianOverviewRepository`, Frontend `Techniker.tsx` + `Einstellungen.tsx`.

## Kontext
Die Techniker-Übersicht (④a, ADR-0051) zeigte „Auslastung" nur als **relativen** Balken
(zum meistausgelasteten Techniker) — ohne Bezug zu einer echten Kapazität. Aussagen wie
„ist zu 80 % gebucht" waren damit nicht möglich. C2 macht daraus eine echte Auslastung.

## Entscheidung
Auslastung = geplante **Termine der nächsten 7 Tage** relativ zur **Soll-Kapazität in
Terminen pro Woche**. Die Kapazität kommt aus zwei Quellen (Nutzerwahl „pro Techniker mit
Standardwert"):
- **Org-Standard** `organization.default_weekly_capacity` (Migration 033, Default 15, CHECK
  1..200) — gilt sofort für alle. Einstellbar unter „Einstellungen → Versand".
- **Pro-Techniker-Überschreibung** `app_user.weekly_capacity` (nullable; NULL ⇒ Standard).
  Editierbar in der Benutzerverwaltung (nur für Techniker; leer = Standard).
- **Effektive Kapazität** = `weekly_capacity ?? default_weekly_capacity`. Der
  `TechnicianOverviewRepository` löst das auf und gibt sie als `capacityPerWeek` je Techniker
  aus; `TechnicianWorkload.Compute` reicht sie nur durch (Zählregeln bleiben rein).

Warum **Termine/Woche** und nicht **Stunden**: Es gibt (noch) keine geschätzte Dauer je
Wartung — eine Stunden-Auslastung bräuchte diesen Vorbau. Termine/Woche ist sofort nutzbar
und für den Betrieb verständlich. Bewusste Nutzerwahl.

Frontend: Der relative Balken weicht einem echten (`next7Count / capacityPerWeek`); über
100 % wird als „über Kapazität" in Warnfarbe gezeigt (überbucht). API-Antworten erweitert um
`capacityPerWeek` (Übersicht), `defaultWeeklyCapacity` (Org-Einstellungen), `weeklyCapacity`
(Benutzer) — additive Felder, keine Bruchänderung.

## Begründung
- **Echte Aussage statt Relativwert.** „12 von 15 diese Woche · 80 %" ist disponierbar; ein
  reiner Vergleichsbalken nicht.
- **Standard + Override** trifft die Realität (Teilzeit/Vollzeit) ohne Pflicht-Pflege: ein
  Wert reicht zum Start, Abweichungen sind optional.
- **Kapazität im Domänencode nur durchgereicht** — die Zählregeln (`TechnicianWorkload`)
  bleiben rein/testbar; die Auflösung (eigener Wert vs. Standard) liegt im Adapter.

## Konsequenzen / Grenzen (ehrlich)
- **„Diese Woche" = nächste 7 Tage** (rollierend), nicht Kalenderwoche Mo–So — passt zum
  bestehenden `next7Count`. Eine echte Kalenderwoche wäre ein Folgeschritt.
- **Nur Termine mit gesetztem Datum** zählen in die Auslastung; offene Aufgaben ohne Termin
  stehen weiter separat als „offen".
- **Keine Stunden/Dauer** — bewusst (kein Dauer-Modell vorhanden). Über 100 % ist möglich und
  wird ehrlich als Überbuchung markiert, nicht gedeckelt.

## Test-Nachweis (real ausgeführt)
- **Unit** (`TechnicianWorkloadTests`): `capacityPerWeek` reicht durch (Tupel um Kapazität
  erweitert) → 214 Unit grün.
- **Integration** (`TechnicianOverviewEndpointsTests`, +2): Org-Standard 20 greift für einen
  Techniker ohne eigenen Wert, ein Techniker mit 8 überschreibt; Kapazität 0 ⇒ 422. Plus
  Org-Einstellungen-/Audit-Tests um das neue Feld ergänzt → **201 Integration** grün.
- **Frontend**: tsc + Build grün; 175 Vitest; Playwright-Smoke der Techniker-Seite zeigt
  „2/15 diese Woche" + „Auslastung diese Woche" (Mock-Build).
