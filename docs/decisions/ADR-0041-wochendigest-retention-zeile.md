# ADR-0041: Wochen-Digest um eine Datenaufbewahrungs-Zeile ergänzen

Status: akzeptiert (2026-07-22).
Bezug: `Messaging/WeeklyDigest.cs` (Zähl-/Rendertext), `WeeklyDigestService`,
`IWeeklyDigestDataPort.GetRetentionDueCountAsync`, `WeeklyDigestDataEfAdapter`,
neu `Crm/RetentionPolicy.cs`. Baut auf ADR-0035 (Retention) + Seq-19 (Dashboard-Hinweis).

## Kontext
Die Datenaufbewahrung (ADR-0035) meldet fällige Anonymisierungen bisher nur, wenn ein
Admin aktiv nachschaut — auf der Übersicht (Seq-19/ADR-0038) und in den Einstellungen.
Ein Betrieb, der die App selten öffnet, kann den Rückstand monatelang übersehen; Art.
5(1)(e) DSGVO (Speicherbegrenzung) verlangt aber ein aktives Nachhalten. Der interne
**Wochen-Digest** (montags an die Betriebsadresse) ist genau der Push-Kanal dafür.

## Entscheidung
Der Digest bekommt eine vierte Kennzahl `RetentionDue` und — bei > 0 — eine eigene Zeile:
„🗂 N gelöschte Kunden sind zur Datenaufbewahrung fällig (Anonymisierung ausstehend) —
Einstellungen → Datenaufbewahrung." `HasContent` schließt die Retention-Zahl ein: ein
Retention-Rückstand zählt NICHT als „alles im grünen Bereich" (Betreff gibt dann keine
Entwarnung).

Die Zählung kommt über eine neue Port-Methode `GetRetentionDueCountAsync(retentionYears)`;
der EF-Adapter wendet **exakt dieselbe Regel** an wie der Retention-Bericht
(`CustomerRepository.RetentionCandidatesAsync`): soft-gelöscht, Frist überschritten, noch
nicht anonymisiert (Sentinel `display_name ≠ 'Gelöschter Kunde'`), org-gescopet (RLS).

Die Frist steht jetzt zentral in einem Domänen-Record `RetentionPolicy(CustomerYears)`
(Default 10 J., aus `Retention:CustomerYears`), als Singleton registriert. Der bestehende
Retention-Endpoint UND der Digest teilen sich diese eine Quelle — vorher las nur der
Endpoint den Config-Wert inline.

## Begründung
- **Push statt Pull.** Der Digest ist der einzige regelmäßige, ungefragte Kanal an den
  Betrieb; die Retention-Pflicht gehört genau dorthin, nicht nur in eine Seite, die man
  aufrufen muss.
- **Eine Regel, zwei Konsumenten.** Zähl-Adapter und Bericht-Repository verwenden dieselbe
  WHERE-Bedingung und dieselbe Frist-Quelle (`RetentionPolicy`) — Digest und Bericht
  können nicht auseinanderlaufen (etwa unterschiedliche „fällig"-Definitionen).
- **Zähllogik zentral im Domänencode.** `RetentionDue` ist ein Parameter von
  `WeeklyDigest.Compute` (nicht aus den Aufgaben ableitbar); die Rendertext-/HasContent-
  Regeln bleiben rein und unit-testbar.

## Konsequenzen / Grenzen
- **Interner Empfänger, keine Kundendaten.** Wie der übrige Digest geht die Zeile an die
  hinterlegte Betriebsadresse (kein Consent/Kill-Switch nötig); sie nennt nur eine ZAHL,
  keine Kundennamen — datensparsam.
- **Kein Auto-Löschlauf.** Der Digest erinnert; anonymisiert wird weiter bewusst je
  Kandidat durch den Admin (ADR-0035, „Bericht + Bestätigung"). Bewusst so.
- **Ich bin kein Anwalt.** Ob die 10-Jahres-Default-Frist für einen konkreten Betrieb
  passt, ist eine rechtliche/steuerliche Frage (Aufbewahrungspflichten vs.
  Löschpflichten) — die Frist ist konfigurierbar.
- **Bewiesen:**
  - Unit: neuer `WeeklyDigestServiceTests`-Fall (2 fällige Kunden ⇒ `RetentionDue==2`,
    `HasContent`, Betreff ohne „grüner Bereich", Body trägt „Datenaufbewahrung"/Plural),
    198 Unit-Tests grün.
  - Integration: `MessagingAdapterTests` — Adapter zählt 0, nach „vor 11 Jahren
    soft-gelöscht" 1, bei Frist 20 J. wieder 0 (gleiche Regel + Frist wie der Bericht);
    `RetentionTests` (Endpoint auf `RetentionPolicy` umgestellt) weiter grün.
