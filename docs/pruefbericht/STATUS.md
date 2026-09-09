# STATUS — Totalprüfung v4 (Master-Checkliste)

**Gedächtnis des Auftrags.** Nach jedem Arbeitspaket fortschreiben. Vollauftrag: `../../AUFTRAG.md`.
Wiederaufnahme: diese Datei lesen, exakt beim „nächsten Schritt" weitermachen.

Branch: `release/totalpruefung`. Konfidenz-Marker: Bestätigt / Glaube ich / Unsicher / Weiß-nicht.

## Ehrliche Einordnung des Ausgangspunkts (Bestätigt)
Vor dem Verankern des Auftrags (Schritt 0) lief bereits ein **Teil-Zyklus 1** — er wurde aus einer
kompaktierten Zusammenfassung getrieben, die den Auftrag als „v2" missverstand und Schritt 0, die
3-Zyklen-Struktur und die Vollständigkeits-Pflicht verlor. Das dort Erledigte ist real und wird
angerechnet (nicht neu gebaut), aber Zyklus 1 ist NICHT abgeschlossen. Bereits erledigt & grün:
- Etappe 0 (CI grün belegt), 16 Funde behoben (V2-1…V2-12, FE-1..3, B7), Deploy-Härtung, lokale
  Generalprobe, 3 Regressionswächter, Merge eines grünen Stands nach `master`.
Das zählt als **Fortschritt in Zyklus 1**, deckt aber Etappe A (Vollabdeckung), B (Quoten),
C (Design-Restliste umsetzen), D, E noch nicht vollständig.

---

## Master-Checkliste (Etappe × Zyklus)

Legende: ☐ offen · ▶ teilweise · ✅ fertig+belegt

| Etappe | Z1 | Z2 | Z3 | Kurzstand |
|---|:--:|:--:|:--:|---|
| **0** CI reparieren | ✅ | ☐ | ☐ | CI grün belegt (Run #83). Z2/Z3: erneut prüfen. |
| **A** 5 Brillen, ganze Codebasis, Arbeitspakete, PRUEFABDECKUNG | ✅ | ✅ | ✅ | Z1: Backend/Migrationen + **Frontend (43 Funde)** + CI/Root + **Deploy/Ops (7)** tief geprüft. **Z2: (a) adversarische Re-Review der 48 eigenen Runde-1-Dateien (5 Funde Z2-1..5); (b) Frische-Augen-Tiefensweep über den UNVERÄNDERTEN Kern → 4 Funde Z2-6..9, alle behoben.** **Z3: „Fehler kommen in Familien" — Geschwistersuche zu jedem Z2-Fund → 1 echtes Geschwister (Z3-1, GetAsync/OpenCents ohne Paid-Guard), behoben; Familie A ohne Geschwister. Schluss-Regression 348/348 Integration + alle Ebenen grün.** |
| **B** Verbesserungen ≥10/≥5/≥15 umgesetzt | ✅ | ☐ | ☐ | **Quoten erfüllt** (12 stark / 6 mittel / >15 leicht) — VERBESSERUNGEN.md „Zyklus 1", ohne Füller, jede mit Beleg. |
| **C** Design PC/Smartphone/Tablet, 4 Zustände, Touch, A11y, Formulare | ▶ | ☐ | ☐ | **Vier-Zustände auf 14 Ansichten umgesetzt** (Skelett+Retry), Fokus-Falle + Signatur-Rotation gefixt. Offen: manuelle Geräte-/Orientierungs-Sichtprüfung (Halte-Grenze ohne echtes Gerät). |
| **D** Android baubar inkl. Tablet | ✅ | ☐ | ☐ | **`:app:assembleDebug` BUILD SUCCESSFUL belegt** (app-debug.apk 4,4 MB). Bug in build.gradle:36 behoben (AND-1). Egress-Annahme überholt (SDK 36+JDK 21 lokal). Tablet über responsive WebView. Signing: Konzept steht, Key = Halte-Ausnahme. |
| **E** iOS bis Mac-Grenze + Store-Anforderungen recherchiert | ✅ | ☐ | ☐ | Store-Anforderungen **neu gegengeprüft (27.07.)**, unverändert gültig; **iPad-Abschnitt ergänzt** (universell, keine Orientierungs-/Device-Sperre, responsive deckt iPad-Größen). Nativer Build = Mac-Grenze (blockiert-extern). |
| **F** Deployment-Reife + GO-LIVE + Generalprobe | ✅ | ☐ | ☐ | Deploy-Härtung + Generalprobe belegt. Z2/Z3: erneut. |
| **G** Bericht & Abschluss (erst nach Z3) | ☐ | — | ☐ | Berichte existieren; finaler Abschluss erst hinter dem Gate nach Z3. |

**Abschluss-Gate (noch NICHT erreicht):** jede Zeile in FEHLERLISTE.md und VERBESSERUNGEN.md hat einen
der 3 Endzustände (behoben / blockiert-extern / entscheidung-nötig) UND alle Master-Punkte ✅.

---

## Aktueller Arbeitsstand
- **Zuletzt erledigt (Zyklus 1):** Frontend-Tiefenprüfung über die GANZE `frontend/src/**`-Fläche
  (5 Subagenten paketweise) — 43 Funde, 1 kritisch (Tenant-Isolation, 3-fach bestätigt), alle mit
  Endzustand in FEHLERLISTE.md („Zyklus 1"). Behoben in 8 Commits (Sicherheit → Datenintegrität →
  Korrektheit → Design-Vier-Zustände → Zeitzone), jeder mit `tsc -b` grün + Vitest 250 grün + Push.
  Etappe B-Quoten erfüllt (VERBESSERUNGEN.md). CI/Root-Skripte/Deploy-kritische selbst geprüft
  (render-pdf-Timeout gehärtet).
- **Zuletzt erledigt (Zyklus 2):** (a) adversarische Re-Review der 48 in Runde 1 geänderten Dateien
  → 5 Funde (Z2-1..5, u. a. ein eigener kritischer Tenant-Bleed in reconcileIdentity), alle behoben;
  (b) **Frische-Augen-Tiefensweep über den UNVERÄNDERTEN Kern** (3 Subagenten: Geld · Schreibwege-
  Isolation · Auth/RLS/Rate-Limit) → 4 echte Funde Z2-6..9 (1 kritisch: Mahnbrief ignorierte
  Teilzahlung; 1 hoch: CORS ohne PATCH bricht native App; 1 mittel: Export-Scheinforderung; 1 leicht:
  Index-Overflow), **alle behoben mit neuen Tests**. Regression nach den Fixes: .NET Unit 290 · tsc 0 ·
  Vitest 256 grün; Integration (Advisory-Lock + Export-Test) im Lauf.
- **Zuletzt erledigt (Zyklus 3):** Familien-Gegenprüfung aller Z2-Funde → 1 Geschwister (Z3-1,
  GetAsync/OpenCents ohne Paid-Guard) gefunden + behoben + Test; Familie A ohne Geschwister.
  **Schluss-Regression grün über ALLE Ebenen: SQL (9) · .NET Unit 290 · .NET Integration 348/348 ·
  tsc 0 · Vitest 256.** (Ein erster Integrationslauf zeigte 134 Fehlschläge — selbstverschuldete
  DB-Kollision, nicht Code: die SQL-Suite droppt `wartungsmanager`, das die Integrationstests parallel
  nutzten; isolierter Wiederholungslauf 348/348. Ehrlichkeitsnotiz in FEHLERLISTE.) Alle 3 Commits
  signiert + gepusht (e9e2810, 0ac5a79, 41847c2).
- **Unabhängiges Verifikations-Gate (2026-09-09, frischer Container, `master` @ `77a7660`):** alle
  SECHS Ebenen von Grund auf neu erhoben (nicht übernommen) und **grün** — SQL-/RLS-Suite,
  .NET Unit **327/0**, .NET Integration **375/0**, `tsc -b`, Vitest **296 (+12 skip)**,
  Browser-E2E **32/32 GRÜN** (3 Profile, echtes Chromium, Wegwerf-PG-16 ohne Docker). Damit ist die
  v4-Restnotiz „E2E lief in dieser Umgebung nicht mit" geschlossen. Details + Kommandos +
  Ehrlichkeitsnotiz (Z-27-Familie erneut aufgetreten und eingefangen) in `ZWEITPRUEFUNG.md`. Keine
  Quelländerung, reine Verifikation. GitHub-Actions-CI in diesem Gate nicht neu angestoßen.
- **Nächster konkreter Schritt / Abschluss-Gate-Stand:** Die inhaltliche Prüfung (Etappen A–F) über
  3 Zyklen ist durch; alle FEHLERLISTE-Funde tragen einen Endzustand. **Für Etappe G (Merge nach
  `main`) fehlt Entscheidung/Freigabe:** (1) Merge nach `main` ist eine schwer umkehrbare, „andere
  Branch"-Aktion — laut Betriebsregeln nur mit ausdrücklicher Freigabe; (2) Etappe C hat einen
  verbleibenden Halte-Grenzfall (manuelle Geräte-/Orientierungs-Sichtprüfung ohne echte Hardware =
  blockiert-extern). Daher: Bericht steht, Merge NICHT autonom ausgeführt — Nutzerfreigabe nötig.
- **Ehemals offene Fragen — vom Nutzer freigegeben („ja") und umgesetzt:**
  1. ✅ Android-Signing-Key erzeugt, signierter Release belegt, Keystore+Passwort separat übergeben.
  2. ✅ Letzter-Admin-Schutz (transaktionaler Invariant + Test) — kein Selbst-Aussperren mehr möglich.
  3. ✅ Client-Fehler-Telemetrie: anonymer, rate-limitierter `/client-errors`-Endpoint (loggt, keine DB).

## Arbeitspaket-Fortschritt (Zyklus 1)
Wird in PRUEFABDECKUNG.md paketweise geführt; hier nur der Zeiger auf das aktuelle Paket.
