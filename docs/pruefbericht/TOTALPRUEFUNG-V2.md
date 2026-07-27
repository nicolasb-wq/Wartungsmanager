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

## Etappe A — fünf Prüfdurchgänge

Pässe 1–3 (Logik/Sicherheit/Daten) über Backend, Migrationen und die sicherheits-/geldkritischen
Pfade sind durch. Ergebnis: **11 verifizierte Funde** (keine Füller), alle behoben und grün belegt.
Details je Fund in `FEHLERLISTE.md` (Abschnitte „Totalprüfung v2" + „Umsetzungsstand Batch 1/2").

**Batch 1 (`76eaef2`)** — Sicherheit/Datenintegrität zuerst:
- V2-5 (KRITISCH) DSGVO/Store-Löschung crashte ab 2 Kunden — auf Wegwerf-DB reproduziert, Migration 054.
- V2-1 (HOCH) Vertrags-`startOn` — der als P-11 „behoben" geführte Fix war nie im Code; jetzt Fenster
  [heute−18 Mon., heute+12 Mon.] mit Test. (Die dokumentierten 90 Tage wären falsch gewesen.)
- V2-6 (HOCH) gelöschte Anlage generierte weiter Aufgaben; V2-2/V2-3/V2-11 (Plan-Datum/Anker/Upsert).

**Batch 2 (`33c2a22`)** — Nebenläufigkeit/Integrität:
- V2-9 Unique `maintenance_plan(asset_id)` (Migration 055, auf Wegwerf-DB belegt),
- V2-10 Unique `invoice(source_quote_id)` (Migration 055, Teilindex),
- V2-7 Foto-Freeze-Trigger `FOR SHARE` (Migration 056),
- V2-8 Vertrags-Erinnerung: SMTP aus der Transaktion gezogen,
- V2-4 Zahlungs-`paidOn`-Schranke.
- Folgekorrektur einer SQL-Testfixture (zweiter Plan auf einer Anlage, seit V2-9 verboten).

Belegt grün: betroffene Integrationstests (42 bzw. 85) + volle SQL/RLS-Suite + Unit-Runner 288/0,
0 Build-Warnungen. Migrationskette 054–056 wendet sauber empty→current an.

> Hinweis zur Historie: Der Commit `33c2a22` trägt wegen eines Shell-Zitatfehlers eine
> abgeschnittene Botschaft (Code vollständig, unverändert). Da Force-Push/History-Rewrite tabu
> sind, wird nicht umgeschrieben; die vollständige Fund- und Belegliste steht hier und in
> `FEHLERLISTE.md`.

### Noch offen in Etappe A
- Pass 4 (Laufzeit/Last): Volllauf aller Testebenen, Tests für bislang ungetestete Funktionen,
  Parallelzugriff. Teilweise erledigt (Suiten grün); systematischer Abschluss folgt.
- Pass 5 (Frische-Augen-Regression): Mustersuche, ob die Fixes neue Fehler einführen.
- `PRUEFABDECKUNG.md`: Häkchen für die in Pässen 1–3 abgedeckten Backend-/Migrationsdateien nachtragen.

## Etappe B–G

Folgen. Stand wird hier fortgeschrieben.
