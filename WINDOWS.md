# Wartungsmanager auf Windows starten

Diese Anleitung ist für den Betrieb **auf deinem eigenen Windows-PC** gedacht
(zum Ausprobieren und für den Einzelplatz). Du brauchst dafür **kein**
Programmierwissen und musst weder .NET noch Node noch PostgreSQL installieren —
alles steckt in „Containern", die ein einziges Programm namens **Docker Desktop**
verwaltet.

> **Ehrlich vorab (ich bin kein Anwalt, nur transparent):** Dies ist die *lokale*
> Variante — die App läuft nur auf diesem Rechner unter `http://localhost:8080`,
> **ohne HTTPS-Verschlüsselung**. Für den echten Betrieb über das Internet (mit
> eigener Adresse und Verschlüsselung) gibt es einen separaten Weg
> (`deploy/compose.prod.yml`). Stell diese lokale Variante **nicht** offen ins
> Internet.

---

## Einmalig: Docker Desktop installieren

1. Öffne im Browser: <https://www.docker.com/products/docker-desktop/>
2. Lade **Docker Desktop für Windows** herunter und installiere es
   (einfach den Anweisungen folgen, PC ggf. einmal neu starten).
3. Starte **Docker Desktop**. Warte, bis unten links das kleine **Wal-Symbol**
   ruhig/grün ist — dann ist Docker bereit.

Das musst du nur **einmal** machen.

---

## App starten

1. Doppelklick auf **`Wartungsmanager-starten.bat`** (liegt in diesem Ordner).
2. Ein schwarzes Fenster geht auf und arbeitet.
   - **Beim allerersten Mal** dauert das einige Minuten — es wird alles gebaut.
     Das ist normal, bitte einfach warten.
   - Bei jedem weiteren Start geht es in wenigen Sekunden.
3. Danach öffnet sich der Browser automatisch auf **`http://localhost:8080`**.
   Falls nicht, öffne diese Adresse selbst im Browser.

Beim ersten Aufruf legst du in der App ein Konto (Betrieb + Login) an —
danach kannst du Kunden, Anlagen, Wartungen usw. anlegen.

---

## App stoppen

Doppelklick auf **`Wartungsmanager-stoppen.bat`**.
Deine Daten (Kunden, Wartungen, Fotos) **bleiben erhalten** und sind beim
nächsten Start wieder da.

---

## Häufige Fragen

**„Docker Desktop läuft nicht"** — Docker Desktop erst starten (Wal-Symbol
abwarten), dann die Start-Datei erneut doppelklicken.

**Die Seite lädt beim ersten Mal nicht sofort** — beim ersten Start wird im
Hintergrund noch gebaut. Ein, zwei Minuten warten und die Seite neu laden.

**Werden E-Mails wirklich verschickt?** — In dieser lokalen Variante **nein**:
Erinnerungs-E-Mails werden nur protokolliert, nicht versendet (damit lokal nichts
ungewollt rausgeht). Für echten Versand müssen SMTP-Zugangsdaten hinterlegt werden.

**Wo liegen meine Daten?** — In einem Docker-Datenspeicher (Volume `pgdata`) auf
diesem PC. Sie überstehen Neustarts und das Stoppen. Nur der Befehl
`docker compose -f deploy\compose.local.yml down -v` (mit `-v`) würde sie löschen —
das macht die Stopp-Datei bewusst **nicht**.

**Kann ich einen anderen Port als 8080 nehmen?** — Ja: in
`deploy\compose.local.yml` bei `web` die Zeile `"8080:80"` auf z. B. `"9000:80"`
ändern; dann läuft die App unter `http://localhost:9000`.
