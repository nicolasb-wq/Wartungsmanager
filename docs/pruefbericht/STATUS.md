# STATUS — Arbeits-Loop

**Gedächtnis des Loops.** Auftrag: `../../AUFTRAG.md` · Backlog: `BACKLOG.md`.
Nach JEDER Runde fortschreiben. Konfidenz-Marker: Bestätigt / Glaube ich / Unsicher / Weiß-nicht.

Branch: `claude/great-noether-iz1qal` · Standard-Branch: **`master`** (nicht `main`).

## Wo der Loop steht

| | |
|---|---|
| **Letzte Runde** | 1 — WM-01 (Content-Security-Policy und Permissions-Policy) |
| **Ergebnis** | erledigt, grün, gemerged als `8170b9e` |
| **Nächster Schritt** | **Runde 2: WM-02** — Zustand in der URL (Filter, Monat, Tabs, Seite, Jahr, offene Dialoge) |
| **Offene Fragen an den Nutzer** | noch keine (WM-05 und WM-06 kommen in Runde 5 bzw. 6 als Entscheidungsvorlage) |

## Belegter Grünstand (Runde 1, von mir selbst erhoben)

Dokumentierte Grünstände früherer Berichte gelten laut Auftrag nicht als Beleg.
Dieser Stand ist in dieser Sitzung neu erhoben, in einem Container, der das
.NET-SDK zunächst gar nicht hatte:

| Ebene | Ergebnis | Kommando |
|---|---|---|
| SQL-/RLS-Suite | grün (Exit 0) | `PGUSER=postgres PGHOST=localhost bash db/tests/run_tests.sh` |
| .NET Unit | **327 bestanden, 0 fehlgeschlagen** (33 Suiten) | `dotnet run --project tests/Wm.Tests -c Release` |
| .NET Integration | **375 bestanden, 0 fehlgeschlagen** | `dotnet test tests/Wm.IntegrationTests -c Release` |
| TypeScript | 0 Fehler | `npx tsc -b` |
| Vitest | **303 bestanden, 12 übersprungen** | `npx vitest run` |
| Browser-E2E | **33/33 GRÜN** (3 Profile, echtes Chromium) | `bash frontend/e2e/run-all-e2e.sh` |

## Umgebung dieses Loops (Bestätigt, selbst erhoben)

| Werkzeug | Stand |
|---|---|
| Node 22.22, npm 10.9, Chromium in `/opt/pw-browsers` | vorhanden |
| PostgreSQL 16.14 Client **und** Server; Wegwerf-Cluster unter `/var/lib/postgresql/wmtest` auf `localhost:5432`, Trust-Auth, Superuser `postgres` | selbst gestartet |
| .NET SDK | **fehlte**; als `10.0.401` nach `/opt/dotnet10` nachinstalliert (`export PATH=/opt/dotnet10:$PATH`) |
| Docker-CLI 29.6.2 | vorhanden, **kein Daemon** (`/var/run/docker.sock` fehlt) ⇒ WM-09 blockiert-extern |

## Rundenprotokoll

### Runde 1 — WM-01 · erledigt

**Was gebaut wurde:** Beide Header sind scharf. Einzige Quelle
`frontend/security-headers.mjs`, wortgleich gespiegelt in `deploy/Caddyfile`,
mitgesendet von `vite preview`, Drift-Wächter als Vitest-Test.

**Zwei Fehler im dokumentierten Vorschlag** (GO-LIVE.md), beide korrigiert:
`microphone=()` hätte den Diktier-Knopf aus ADR-0054 still in den Fehlerpfad
geschickt; `camera=()` war ein ohne echtes Gerät unprüfbares Risiko für den
`<input capture>`-Pfad auf Android. Beide jetzt `(self)`.
Zusätzlich: kein `upgrade-insecure-requests` (hätte `WM_DOMAIN=:80` und
`vite preview` gebrochen), `worker-src`/`manifest-src` explizit (ältere Safari
lösten `worker-src` über `child-src` auf — der Service Worker wäre still ausgefallen).

**Ehrlichkeitsnotiz — mein eigener Fehler im ersten Anlauf.** Ich hatte den
Erkundungslauf nur gegen `vite preview` gefahren und daraus geschlossen, die
Richtlinie trage überall. Der erste vollständige Lauf war deshalb **ROT: 28 von
33 Szenarien**. Ursache, durch die Browser-Meldung selbst belegt:
`@vitejs/plugin-react` spritzt im Dev-Betrieb den React-Refresh-Preamble als
Inline-`<script>` ein, das `script-src 'self'` zu Recht ablehnt — die App bootete
nicht. Im Produktions-Bundle existiert dieses Script nicht, weshalb alle
Preview-Profile grün blieben. `'unsafe-inline'` zu ergänzen hätte den Schutz in
Produktion aufgehoben; stattdessen tragen Caddy und `vite preview` die scharfe
Richtlinie, der Dev-Server keine (`WM_CSP_MODE` setzt es bewusst außer Kraft).

**Benannte Restlücke:** Die Dev-Server-Szenarien (Kernpfad, elf Offline-Slices,
Fotos, Faktura) laufen damit nicht unter der CSP. Als Ersatz prüft `csp-e2e.mjs`
die drei Direktiven, von denen sie abhängen, direkt unter Durchsetzung
(`blob:`-Bild, `data:`-Bild, `fetch` auf eigenen Origin). Vollständiges Schließen
als **WM-13** im Backlog, Priorität 2.

**Neue Backlog-Punkte aus dieser Runde:** WM-11 (CSP-Verstöße in Produktion
einsammeln), WM-12 (Doku-Abgleich), WM-13 (E2E-Profil gegen den Produktions-Build).

---

# Historie: Totalprüfung v4 (abgeschlossener Vorgänger-Auftrag)

> Der Auftrag dazu liegt in `AUFTRAG-totalpruefung-v4.md`. Der folgende Abschnitt
> ist der Stand bei dessen Abschluss und wird nicht mehr fortgeschrieben.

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
