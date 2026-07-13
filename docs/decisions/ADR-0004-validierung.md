# ADR-0004: Eingabevalidierung von Hand statt FluentValidation

Status: akzeptiert (2026-07-13, B6) · Bezug: Vertrag §2–§6

## Kontext
Der API-Vertrag nannte FluentValidation als Option für die Request-Validierung
(displayName nicht leer, E-Mail-Format, PLZ 5-stellig, Intervall 1–120 …). Die
Frage war bei B6 offen.

## Entscheidung
Validierung **von Hand** über einen kleinen `Validator` (Wm.Api/Common):
- Fluent-API (`Require`/`Check`/`Email`/`PostalCode`/`IfPresent`), sammelt
  Feld→Fehler und liefert bei Verstößen ein **422**-`ValidationProblem`
  (nicht der ASP.NET-Default 400 — der Vertrag verlangt 422 für Validierung).
- Deutsche Fehlertexte (Endnutzer = Handwerksbetriebe).
- `Validator.Single(field, message)` als Kurzform für Einzelfehler.

## Begründung
- **Wenige, einfache Regeln.** Die Validierung ist pro DTO eine Handvoll Zeilen;
  eine Regel-Engine wäre Overkill.
- **Keine weitere Abhängigkeit.** Konsistent mit der Auth-Validierung (B5), die
  bereits so gebaut ist. Weniger Angriffsfläche, kleinere Build.
- **Testbar und explizit.** Die Regeln stehen sichtbar im DTO (`Validate()`),
  nicht in einer separaten Validator-Klasse mit Reflection-Magie.
- **Kein Framework-Lock-in.** Sollte die Validierung je komplex werden
  (bedingte Regeln, Querfeld-Validierung über viele DTOs), ist der Wechsel zu
  FluentValidation lokal und schmerzarm.

## Konsequenzen
- Jedes Input-DTO hat eine `Validate()`-Methode, die `IResult?` liefert
  (null = ok). Der Endpoint ruft `if (input.Validate() is { } problem) return problem;`.
- Domänen-Invarianten (Zustandsübergänge, Freeze) bleiben in der Domäne bzw. DB
  und werden über den zentralen Exception-Handler zu 409/422 — die
  API-Validierung deckt nur die Eingabeform ab, nicht die Fachlogik.
