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
| **WM-01** | Content-Security-Policy und Permissions-Policy scharfschalten | 1 | offen | Laut `GO-LIVE.md` vorbereitet aber nicht aktiv, während die App nutzereingegebene Texte rendert; zuerst Report-Only, dann durchsetzen, damit nichts still bricht. |
| **WM-02** | Zustand in der URL (Filter, Monat, Tabs, Seite, Jahr, offene Dialoge) | 1 | offen | Bricht Design-Regel 3 des projekteigenen `CLAUDE.md`; selbst gesetzte Regel wiegt schwerer als Komfort. Gilt für alle betroffenen Ansichten. |
| **WM-03** | Dunkel-Modus dauerhaft speichern | 2 | offen | Systemeinstellung bleibt Vorgabe, eine ausdrückliche Auswahl überschreibt sie dauerhaft. |
| **WM-04** | Befehlspalette: Suche nach Kunde, Anlage, Auftrag, Seriennummer | 2 | offen | Der Platzhalter verspricht Suche, die Palette kann sie nicht; braucht einen mandantensauberen, rollengeprüften Such-Endpunkt mit Treffergrenze. |
| **WM-05** | Kapazität durchsetzen statt nur warnen | 3 | offen | Drei vertretbare Wege (harte Sperre / Sperre mit Übersteuerung / Warnung belassen) ändern Büro-Arbeitsabläufe ⇒ Vorschlag erarbeiten und vorlegen, nicht eigenmächtig verschärfen. |
| **WM-06** | Routenoptimierung beim automatischen Einplanen | 3 | offen | Umfang und Nutzen bewerten, Vorschlag mit Aufwand vorlegen; Bau erst nach Zustimmung. |
| **WM-07** | Nativer iOS-Build | 4 | offen | Build selbst braucht Mac + Xcode (extern); in dieser Runde ist nur das Runbook auf Vollständigkeit zu prüfen, danach Zustand setzen. |
| **WM-08** | Geräte-Sichtprüfung auf echter Hardware | 4 | offen | Prüfung selbst braucht echte Geräte (extern); in dieser Runde ist die Checkliste fertigzustellen, danach Zustand setzen. |
| **WM-09** | Zusammenspiel der Produktionscontainer (Caddy mit echtem TLS, Backup-Dauerläufer) | 4 | blockiert-extern | **Docker-Umgebung fehlt konkret:** Docker-CLI 29.6.2 ist installiert, aber es läuft kein Daemon — `/var/run/docker.sock` existiert nicht, `docker ps` scheitert. Ohne Daemon kein Compose-Hochlauf. Zusätzlich braucht echtes TLS eine Domain. |
| **WM-10** | Merge nach `main` | 4 | offen | Freigabe liegt mit diesem Auftrag vor; Punkt wird erledigt, sobald der erste grüne Stand gemerged ist. Hinweis: der Standard-Branch dieses Repos heißt `master`, nicht `main`. |

## Neu dazugekommen (in den Runden gefunden)

_(noch leer)_
