# ADR-0014: Rollen-Policy auf den Mutations-Endpunkten

Status: akzeptiert (2026-07-18) · Bezug: Program.cs (Policies), alle Mutations-Endpunkte, RoleAuthorizationTests · revidiert die „bewusst belassen"-Notiz aus dem Cross-Audit (2026-07-18)

## Kontext
Bis hierher war die Autorisierung grob: **admin-only** für Benutzer-/Org-Verwaltung
und Audit, **jeder Angemeldete** für ALLES andere — inklusive Kunden löschen,
Wartungspläne überschreiben, das ganze Team umterminieren, CSV-Massenimport und
Verkaufschancen-Status. Der Cross-Audit hatte das als „by design, kleiner Betrieb"
belassen. Diese Annahme ist für ein Mehrbenutzer-SaaS zu lax: sobald ein Betrieb
Monteure als eigene Logins anlegt (genau der UM-Slice), kann ein Techniker-Token
(oder ein geleaktes) office-fremde Daten zerstören. Die drei Rollen existieren
bereits (`UserRole { Admin, Office, Technician }`), wurden aber nur für die
Benutzerverwaltung ausgewertet.

## Entscheidung
Drei Autorisierungsebenen, als ASP.NET-Policies in `Program.cs`:

| Policy | Rollen | Endpunkte |
|---|---|---|
| `admin` | admin | Users-CRUD, Org-Einstellungen, Audit-Log (unverändert) |
| `office` | admin, office | CRM-Schreiben (Kunden create/update/delete, **Objekte** create/update), Planpflege (PUT/DELETE/generate), Bulk-Assign, Bulk-Schedule, CSV-Import, Verkaufschancen-Status |
| — (nur `RequireAuthorization()`) | alle Rollen | **Feldarbeit:** Aufgabenstatus (`/tasks/{id}/status`), Protokolle (start/patch/complete), **Anlagen create/update + Räume create**; sowie **alle GET-Lesezugriffe** |

`office` = `RequireRole("admin","office")` — Admin ist immer eingeschlossen. Die
Policy hängt **pro Endpunkt** an den Schreib-Routen; die GET-Routen derselben
Gruppen bleiben für jede Rolle offen (der Techniker braucht Kunden-/Anlagensicht
im Feld).

## Begründung
- **Least Privilege ohne Feldarbeit zu behindern:** Der Monteur tut genau das,
  was sein Job ist (Termin starten/abschließen, Protokoll ausfüllen) und sieht
  alles, was er dafür braucht — kann aber die Büro-Stammdaten und die Disposition
  nicht verändern.
- **Office als Dispo-Rolle:** Das Büro (Terminplanung, Kundenpflege,
  Verkaufschancen-Nachverfolgung) ist genau die `office`-Ebene; Admin ist der
  Inhaber/Meister mit zusätzlich Benutzer-/Org-Hoheit.
- **Anlagen-Stammdaten sind Feldarbeit (revidiert 2026-07-18, Nutzerentscheidung
  „Feld darf"):** Anlagen anlegen/korrigieren (z. B. Seriennummer vor Ort) und
  Räume zum Platzieren anlegen sind **Feldarbeit** (alle Rollen). Der Monteur ist
  die Person, die die Anlage physisch vor sich hat. **Objekte** (Gebäude/Adresse/
  Zugangshinweise) bleiben Büro — das ist Stammdatenpflege des Kunden-Standorts,
  kein Feldbefund. **Planpflege** (Wartungsintervall) bleibt Büro, weil sie die
  Erinnerungs-/Dispo-Automatik steuert, nicht die Anlage selbst beschreibt.

## Konsequenzen
- Bewiesen (RoleAuthorizationTests, 3 Fälle): Techniker-Token → **403** auf
  Kunden-POST/PUT/DELETE, Bulk-Assign, Bulk-Schedule, Defect-Status, **Objekt-PUT**,
  **Plan-PUT**; Techniker → **200** auf GET Kunden/Aufgaben und **kein 403** (sondern
  404) auf `/tasks/{id}/status`, `/assets/{id}` (PUT), `/properties/{id}/assets`,
  `/properties/{id}/rooms` (Feldarbeit erlaubt, Domäne meldet fehlendes Objekt);
  Office-Token → **201** auf Kunden-POST, **kein 403** auf Bulk-Assign.
- **Frontend-Spiegelung (ADR-Prinzip „Drift = Defekt"):** siehe Umsetzung in
  `AuthContext` (`isOffice`) und den betroffenen Seiten — office-only Schreib-
  Aktionen werden für Techniker ausgeblendet, Lesesichten bleiben. Die 403-
  Fehleranzeige (Cross-Audit-Banner) bleibt als zweites Netz bestehen.
- Kein Datenbank-/Schema-Effekt; reine API-Autorisierung. RLS-Mandantentrennung
  ist davon unberührt (orthogonal: RLS trennt Betriebe, Rollen trennen Aufgaben).
