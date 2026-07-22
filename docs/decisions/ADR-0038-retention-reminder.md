# ADR-0038: Retention-Reminder auf der Übersicht

Status: akzeptiert (2026-07-22). Schließt die in **ADR-0035** notierte Grenze „manuell
angestoßen — ein Betrieb, der den Bericht nie ansieht, minimiert nicht".
Bezug: `components/RetentionNotice.tsx`, `pages/Dashboard.tsx`. Test:
`RetentionNotice.test.tsx` (jsdom).

## Kontext
ADR-0035 baute den Datenaufbewahrungs-Bericht als Einstellungen-Sektion — nützlich,
aber passiv: er wirkt nur, wenn ein Admin dort hinschaut. Für die Speicherbegrenzung
(Art. 5 (1)(e)) fehlte ein aktiver Anstoß.

## Entscheidung
Auf der **Übersicht** (Landeseite) zeigt ein admin-only Hinweis, wenn
Retention-Kandidaten fällig sind: „N Kunden sind zur Datenaufbewahrung fällig … in den
Einstellungen ansehen →" (Link auf `/einstellungen`). Umgesetzt als schlanke,
präsentationale Komponente `RetentionNotice({ count })` (rendert `null` bei 0), die das
Dashboard mit dem Ergebnis von `customersApi.retentionCandidates()` speist — die
Abfrage läuft NUR für Admins (`enabled: isAdmin`, der Endpoint ist admin-gated).

## Begründung
- **Push statt Pull, aber leichtgewichtig.** Der Hinweis erscheint dort, wo der Admin
  ohnehin landet — ohne den WeeklyDigest/Mail-Pfad anzufassen (der die Retention pro
  Org im Job berechnen müsste; schwerere Plumbing). In-App-Sichtbarkeit deckt den
  „nie hingeschaut"-Fall ab.
- **`role="status"`.** Der Hinweis ist eine höfliche Live-Region — beim Erscheinen
  angesagt, nicht unterbrechend (a11y, ADR-0034).
- **Präsentational + unit-testbar.** `count` rein, JSX raus ⇒ der Rendervertrag
  (nichts bei 0; Hinweis + Einstellungen-Link bei >0; korrekter Singular) ist mit
  einem echten Client-Render (jsdom) bewiesen, ohne das ganze Dashboard zu mocken.

## Konsequenzen / Grenzen
- **Kein Mail-Push.** Wer die App eine Weile nicht öffnet, sieht den Hinweis nicht —
  eine WeeklyDigest-Zeile wäre der nächste Schritt (verworfen für dieses Increment
  wegen der Job-Plumbing; der Kandidaten-Query ließe sich dort wiederverwenden).
- **Nur Admin.** Bewusst — Retention/Anonymisierung ist admin-gated (ADR-0035).
- **Bewiesen:** 3 Vitest (RetentionNotice: leer bei 0, Hinweis+Link bei >0, Singular),
  132 Vitest gesamt, tsc + Build grün, Übersicht bleibt a11y-sauber (0 serious/critical,
  hell + dunkel).
