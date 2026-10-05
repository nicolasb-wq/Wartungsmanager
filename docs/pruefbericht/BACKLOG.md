# BACKLOG — Arbeits-Loop

**Gedächtnis des Loops.** Auftrag: `../../AUFTRAG.md` · Stand: `STATUS.md`.
Nach JEDER Runde fortschreiben. Ein Punkt pro Runde, Auswahl nach Priorität.

**Zustände — nur diese vier:** `offen` · `erledigt` · `blockiert-extern` · `entscheidung-nötig`.
„später", „todo", „teilweise" gibt es nicht.

## Umgebungsbefund (Runde 0, selbst erhoben — Bestätigt)

Der Container, in dem der Loop läuft, hat:

| Werkzeug | Stand | Folge für den Loop |
|---|---|---|
| Node 22.22 + npm 10.9 | vorhanden | `tsc -b`, Vitest, Browser-E2E laufen |
| Chromium (`/opt/pw-browsers`) | vorhanden | E2E + PDF-Rendering laufen |
| PostgreSQL 16.14 Client **und** Server-Binaries (`/usr/lib/postgresql/16/bin`) | vorhanden | SQL-/RLS-Suite und .NET-Integrationstests laufen gegen eine Wegwerf-DB |
| .NET SDK | **fehlte**, in Runde 0 nachinstalliert: `10.0.401` nach `/opt/dotnet10` | .NET Unit + Integration laufen; `export PATH=/opt/dotnet10:$PATH` nötig |
| Docker-CLI 29.6.2 | vorhanden, **aber kein Daemon** (`/var/run/docker.sock` fehlt) | WM-09 bleibt extern blockiert |

## Punkte

| Kennung | Titel | Prio | Zustand | Begründung / Stand |
|---|---|:--:|---|---|
| **WM-01** | Content-Security-Policy und Permissions-Policy scharfschalten | 1 | **erledigt** | Runde 1. Beide Header aktiv und durchgesetzt; Quelle `frontend/security-headers.mjs`, gespiegelt in `deploy/Caddyfile`, mitgesendet von `vite preview`. Zwei Fehler im dokumentierten Vorschlag korrigiert (`microphone=()` hätte das Diktat nach ADR-0054 abgeschaltet, `camera=()` war ein unprüfbares Risiko für den Foto-Knopf). Belege: `csp-e2e.mjs` (echtes Chromium, 17 Ansichten, blob:/data:/fetch direkt geprüft, kein Verstoß), `securityHeaders.test.ts` (Drift-Wächter gegen den Caddyfile, Rot-Probe gemacht), E2E 33/33 grün. Restlücke als WM-13 benannt. |
| **WM-02** | Zustand in der URL (Filter, Monat, Tabs, Seite, Jahr, offene Dialoge) | 1 | **erledigt** | Runde 2. Neuer Hook `lib/urlZustand.ts` mit getippten, validierenden Codecs; umgestellt: Aufgaben (status/monat/plz), Kunden (suche/seite), Auswertungen (jahr), Plan (ansicht/tag), Einsatzplan (ansicht/tag), Heute (techniker), Einstellungen (protokollSeite), UiPreview (tab), Techniker (chat), KundenDetail (anlage). **Regel-3-Teil „geöffnetes Objekt" war schon erfüllt** — über die Pfad-Parameter `/kunden/:id` usw. **Bewusst lokal geblieben:** Dialoge, die ungesendete Entwürfe hosten, weil `.claude/rules/ui-design.md` verlangt, Entwürfe beim Mandantenwechsel zu verwerfen, eine URL den Wechsel aber überlebt; Begründung als `BEWUSST_LOKAL` im Wächter-Test. Belege: 9 Hook-Tests (u. a. Müll-Eingaben), 14 Konventions-Wächter-Tests, beide mit Rot-Probe; E2E 33/33. |
| **WM-03** | Dunkel-Modus dauerhaft speichern | 2 | offen | Systemeinstellung bleibt Vorgabe, eine ausdrückliche Auswahl überschreibt sie dauerhaft. |
| **WM-04** | Befehlspalette: Suche nach Kunde, Anlage, Auftrag, Seriennummer | 2 | offen | Der Platzhalter verspricht Suche, die Palette kann sie nicht; braucht einen mandantensauberen, rollengeprüften Such-Endpunkt mit Treffergrenze. |
| **WM-05** | Kapazität durchsetzen statt nur warnen | 3 | offen | Drei vertretbare Wege (harte Sperre / Sperre mit Übersteuerung / Warnung belassen) ändern Büro-Arbeitsabläufe ⇒ Vorschlag erarbeiten und vorlegen, nicht eigenmächtig verschärfen. |
| **WM-06** | Routenoptimierung beim automatischen Einplanen | 3 | offen | Umfang und Nutzen bewerten, Vorschlag mit Aufwand vorlegen; Bau erst nach Zustimmung. |
| **WM-07** | Nativer iOS-Build | 4 | offen | Build selbst braucht Mac + Xcode (extern); in dieser Runde ist nur das Runbook auf Vollständigkeit zu prüfen, danach Zustand setzen. |
| **WM-08** | Geräte-Sichtprüfung auf echter Hardware | 4 | offen | Prüfung selbst braucht echte Geräte (extern); in dieser Runde ist die Checkliste fertigzustellen, danach Zustand setzen. |
| **WM-09** | Zusammenspiel der Produktionscontainer (Caddy mit echtem TLS, Backup-Dauerläufer) | 4 | blockiert-extern | **Docker-Umgebung fehlt konkret:** Docker-CLI 29.6.2 ist installiert, aber es läuft kein Daemon — `/var/run/docker.sock` existiert nicht, `docker ps` scheitert. Ohne Daemon kein Compose-Hochlauf. Zusätzlich braucht echtes TLS eine Domain. |
| **WM-10** | Merge nach `main` | 4 | **erledigt** | Runde 1. Erster grüner Stand als `8170b9e` nach **`master`** gemerged und gepusht (der Standard-Branch dieses Repos heißt `master`, nicht `main`). Grünstand selbst erhoben: SQL grün · Unit 327/0 · Integration 375/0 · tsc 0 · Vitest 303/0 · E2E 33/33. |

## Neu dazugekommen (in den Runden gefunden)

| Kennung | Titel | Prio | Zustand | Begründung / Stand |
|---|---|:--:|---|---|
| **WM-11** | CSP-Verstoßmeldungen in Produktion einsammeln (`report-to`) | 3 | offen | Gefunden in Runde 1 (WM-01): die CSP ist scharf, aber ein Verstoß im echten Betrieb bleibt unsichtbar — niemand erfährt davon. Es gibt schon den anonymen, rate-limitierten `/api/v1/client-errors`-Endpunkt; der Browser schickt CSP-Berichte aber als `application/csp-report` mit anderem Schema, und ein unauthentifizierter Melde-Endpunkt ist eine eigene Angriffsfläche (Verstärkung, Müll-Flut). Eigene Runde mit eigenem Rate-Limit und eigenem Test, nicht an WM-01 angehängt. |
| **WM-13** | E2E-Profil fuer die Kernpfade gegen den Produktions-Build (Schreibpfade unter CSP) | 2 | offen | Gefunden in Runde 1 (WM-01): der Vite-Dev-Server kann die scharfe CSP nicht tragen (Inline-Preamble von @vitejs/plugin-react), deshalb laufen Kernpfad, die elf Offline-Slices, Fotos und Faktura NICHT unter der Richtlinie, die in Produktion gilt. `csp-e2e.mjs` prueft die drei kritischen Direktiven jetzt direkt (blob:, data:, fetch self), aber ein Profil, das Kernpfad + Foto + Unterschrift + PDF gegen `vite preview` faehrt, wuerde die echte Luecke schliessen. Kein Blocker, aber die groesste verbleibende Luecke in der CSP-Absicherung. |
| **WM-14** | Tastaturkürzel aus `.claude/rules/ui-design.md` umsetzen oder die Regel korrigieren | 3 | offen | Gefunden in Runde 2: die pfadgebundene UI-Regel schreibt die Kürzel `g a`, `n`, `e` und `⌘Enter` (Formular speichern) fest; implementiert sind nur `⌘K`/`Strg+K` und `/` für die Befehlspalette. Entweder umsetzen oder die Regel auf den Ist-Stand bringen — eine Regel, die der Code nicht erfüllt, ist genau der Fall, den WM-02 gerade behoben hat. |
| **WM-12** | `docs/api-contract.md` und `deploy/README.md` auf die neuen Header prüfen | 4 | offen | Gefunden in Runde 1: beide Dokumente beschreiben die Antwort-Header des Betriebs; ob sie die CSP/Permissions-Policy erwähnen müssen, ist noch nicht geprüft. Kleiner Doku-Abgleich, kein Code. |
