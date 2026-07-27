# Totalprüfung & Release-Reife v2 — Arbeitsprotokoll

Branch: `release/totalpruefung` (aus `master` @ `4dc969a`, dem grünen Stand).
Konfidenz-Marker: **Bestätigt** (Test/Repro belegt) · **Glaube ich** (Code gelesen) ·
**Unsicher** (Indiz) · **Weiß ich nicht** (offen).

Diese Datei ist das laufende Protokoll der v2-Prüfung. Detailfunde stehen in
`FEHLERLISTE.md`, Verbesserungen in `VERBESSERUNGEN.md`, die Dateiabdeckung in
`PRUEFABDECKUNG.md`.

---

## Etappe 0 — CI wieder grün (höchste Priorität)

**Ausgangsbehauptung im Auftrag:** `CI / integration-tests` sei ROT — „7 Tests failed,
285 passed, Exit-Code 1" plus Build-Warnungen; namentlich `OpenItemsEndpoint` (Assert 500
vs 0), `DunningEndpoint` (`KeyNotFoundException`), mehrere `DocumentEmail` (OK vs
InternalServerError).

**Befund (Bestätigt):** Dieser rote Stand ist **überholt**. Er lag vor den Fixes dieser
Sitzung. Der aktuelle Stand:

| Beleg | Ergebnis |
|---|---|
| GitHub Actions `CI` Run **#70**, `master` @ `4dc969a` | **completed / success** (alle Jobs) |
| Lokal: `Wm.IntegrationTests`, Filter OpenItems ∨ Dunning ∨ DocumentEmail | **13 bestanden, 0 fehlgeschlagen** (19 s) |
| Lokal: `dotnet build Wartungsmanager.slnx -c Release` | **0 Warnung(en)** |
| Lokal: `Wm.Tests` (Unit-Runner) | **288 bestanden, 0 fehlgeschlagen** |
| Lokal: `frontend` `tsc -b` | **Exit 0, keine Typfehler** |

Die im Auftrag genannten drei Testfamilien existieren und **bestehen**. Es gab nichts an
`OpenItems`/`Dunning`/`DocumentEmail` zu reparieren — die Ursachen waren in vorherigen
Etappen bereits an der Wurzel behoben; die CI-Momentaufnahme im Auftrag war älter als diese
Fixes. Der Auftrag selbst weist darauf hin, dass frühere Ergebnisse (auch die im Auftrag
zitierten) überprüfungsbedürftig sind — genau das wurde hier getan.

**Etappe 0: abgeschlossen, belegt.** Es wird kein roter Stand kaschiert; die Grün-Belege
sind oben nachvollziehbar reproduzierbar.

---

## Etappe A — fünf Prüfdurchgänge (läuft)

Siehe `PRUEFABDECKUNG.md` für die Datei-mal-Durchgang-Matrix. Funde laufen fortlaufend in
`FEHLERLISTE.md` ein.

## Etappe B–G

Folgen. Stand wird hier fortgeschrieben.
