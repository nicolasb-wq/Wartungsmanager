# ADR-0035: Datenaufbewahrung / Retention (Bericht + Admin-Bestätigung)

Status: akzeptiert (2026-07-22, Nutzerentscheidungen: Auslöser „soft-gelöscht nach
N Jahren", Frist „10 Jahre", Modus „Bericht + Admin bestätigt").
Bezug: `CustomerRepository.RetentionCandidatesAsync`; `GET
/customers/retention-candidates` (admin) mit `RetentionInfoDto`; Frontend
`Einstellungen.tsx` (Sektion „Datenaufbewahrung"), `types.ts`/`httpApis.ts`/
`mockStore.ts`. Tests: `RetentionTests.cs`, `mockStore.test.ts`. Baut auf der
Anonymisierung (0025/0030) auf.

## Kontext
Art. 5 (1)(e) DSGVO verlangt Speicherbegrenzung: personenbezogene Daten nicht länger
aufbewahren als nötig. Bisher blieben soft-gelöschte Kunden (`deleted_at` gesetzt,
PII erhalten — für Undo/rechtliche Nachfragen) unbegrenzt liegen. Es fehlte ein
Mechanismus, der abgelaufene Aufbewahrung sichtbar macht.

## Entscheidung
1. **Auslöser: soft-gelöscht + Frist.** Kandidaten sind Kunden mit
   `deleted_at < now − N Jahren`, die noch NICHT anonymisiert sind (Sentinel:
   `display_name ≠ 'Gelöschter Kunde'`). Aktive Kunden sind nie betroffen.
2. **Frist konfigurierbar, Default 10 Jahre** (`Retention:CustomerYears`) — orientiert
   an gängigen handels-/steuerrechtlichen Aufbewahrungsfristen.
3. **Modus: Bericht + Bestätigung.** `GET /customers/retention-candidates` (admin,
   org-gescopet via RLS) LISTET die fälligen Kunden; die Anonymisierung stößt der
   Admin je Kandidat bewusst über den bestehenden `POST /{id}/anonymize` an. **Kein
   automatischer Massen-Löschlauf** — die Anonymisierung ist unwiderruflich, daher
   menschliche Freigabe je Fall.
4. **Frontend:** eine admin-only Sektion „Datenaufbewahrung" in den Einstellungen
   zeigt Frist + Liste; je Zeile ein „Anonymisieren"-Button (mit Rückfrage), nach
   Erfolg wird die Liste aktualisiert.

## Begründung
- **Sicherster Auslöser:** an die bewusste Office-Löschung (`deleted_at`) gekoppelt —
  ein ruhender AKTIVER Bestandskunde wird nie versehentlich anonymisiert (die
  verworfene Alternative „ohne Aktivität seit N Jahren" hätte genau das riskiert).
- **Bericht statt Automatik (Nutzerwahl):** ein stiller Job, der unwiderruflich PII
  entfernt, ist gefährlich; die Sichtbarmachung + Einzelbestätigung ist nachvollziehbar
  und auditiert (die Anonymisierung selbst schreibt `customer.anonymized`).
- **Kein neuer Löschpfad:** die Retention nutzt die bestehende, getestete
  Anonymisierung (0025/0030) — nur die Auswahl der fälligen Kandidaten ist neu.

## Konsequenzen / Grenzen
- **Ich bin kein Anwalt.** Die konkrete Frist (10 J.) und ob „Anonymisieren" die
  Aufbewahrungs-/Löschpflichten im Einzelfall erfüllt, sind rechtlich zu prüfen; die
  Frist ist per Config anpassbar.
- **Manuell angestoßen:** die Fälligkeit wird gezeigt, aber nichts passiert von selbst
  — ein Betrieb, der den Bericht nie ansieht, minimiert nicht. Ein optionaler
  Erinnerungs-/Automatik-Modus (verworfene Alternative) wäre später nachrüstbar, mit
  demselben Kandidaten-Query.
- **Bewiesen:** 166 Integration (+3 `RetentionTests`: nur lange-gelöschte-nicht-
  anonymisierte sind fällig, org-gescopet, admin-only 403), 125 Vitest (+1 Mock-
  Parität), tsc + Build grün.
