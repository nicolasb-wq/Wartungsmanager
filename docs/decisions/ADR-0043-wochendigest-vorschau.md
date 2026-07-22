# ADR-0043: Wochen-Digest-Vorschau für Admins

Status: akzeptiert (2026-07-22).
Bezug: `WeeklyDigestService.PreviewAsync`, `Jobs/JobEndpoints.cs`
(`POST /jobs/weekly-digest/preview`), `Einstellungen.tsx`, `jobsApi.previewDigest`.
Baut auf ADR-0041 (Retention-Zeile im Digest).

## Kontext
Der interne Wochen-Digest (montags an die Betriebsadresse) ist der einzige regelmäßige
Push an den Betrieb — seit ADR-0041 inkl. der fälligen Datenaufbewahrung. Bisher konnte
niemand ihn on demand ansehen: Ob Inhalt und Zahlen stimmen, zeigte sich erst Montag früh
in der echten Mail. Für Ops (stimmt die Digest-Adresse? was steht drin?) und zum Prüfen
der neuen Retention-Zeile fehlte eine Vorschau.

## Entscheidung
`WeeklyDigestService` bekommt neben `RunAsync` (rendert **und** sendet) ein
`PreviewAsync`, das über denselben Pfad rendert, aber **nicht** sendet. Beide teilen sich
`ExecuteAsync(send)`. `DigestResult` trägt jetzt zusätzlich `Subject` + `Body`, damit die
Vorschau exakt das zeigt, was versendet würde.

Ein neuer admin-Endpoint `POST /api/v1/jobs/weekly-digest/preview` (RLS-gebunden, eigene
Org) liefert Kennzahlen (überfällig / diesen Monat fällig / unbestätigt / Retention) plus
Betreff + Text bzw. `skippedReason`, wenn keine Digest-Adresse hinterlegt ist. Im Frontend
sitzt in „Einstellungen → Versand" ein Knopf „Wochen-Digest-Vorschau", der Betreff + Text
anzeigt — mit dem klaren Hinweis „es wird nichts gesendet".

## Begründung
- **Ein Renderpfad, zwei Modi.** Vorschau und echter Versand rufen dieselbe Zähl-/
  Renderlogik über `ExecuteAsync(send)`; die Vorschau kann nicht vom Montags-Versand
  abweichen. Nur das `mail.SendAsync` entfällt.
- **Read-only, keine Nebenwirkung.** Die Vorschau sendet nichts und ändert nichts — daher
  bewusst **nicht** auditiert (anders als der Reminder-Lauf, der versendet). Sie ist
  org-gebunden (RLS), admin-only.
- **Neben den Reminder-„Jetzt senden"-Knopf.** Gleiche Stelle, gleiches Muster; der
  Betrieb findet beide Ops-Aktionen zusammen.

## Konsequenzen / Grenzen
- **Vorschau braucht eine Digest-Adresse.** Ist keine gesetzt (leere Org-Adresse), zeigt
  die Vorschau den `skippedReason` statt eines Textes — ehrlich („so würde es übersprungen"),
  weil der Org-Name/Empfänger aus derselben Quelle kommt wie beim echten Lauf.
- **Kein „jetzt senden" für den Digest.** Bewusst nur Vorschau: der Digest ist intern und
  soll planmäßig montags kommen; ein Ad-hoc-Versand hätte wenig Nutzen und mehr Verwirrung.
- **Bewiesen:**
  - Unit: `PreviewAsync` rendert Betreff + Text (inkl. Retention-Zeile), sendet aber NICHT
    (`mail.Count==0`), `Sent==false`. 199 Unit-Tests grün.
  - Integration (`JobEndpointsTests`): Admin bekommt Zahlen + Body (überfällige Aufgabe +
    1 Retention-Kandidat sichtbar, „Datenaufbewahrung" im Text), Techniker ⇒ 403. 175
    Integrationstests grün.
  - Frontend: Mock-Parität + durchstich-Assertion gegen den echten Endpoint (Kennzahlen +
    Text ohne Skip); 139 Vitest, tsc + Build grün, axe-Pass weiter grün (Einstellungen).
