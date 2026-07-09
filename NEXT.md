# NEXT.md — Roadmap bis zur arbeitsfähigen Software (Stand: 2026-07-09)

> Vollständige Session-Historie: `docs/NEXT-archiv-2026-07-09.md`

## Verifizierter Ist-Stand (in DIESER Session selbst getestet, nicht übernommen)
- ✅ **191** .NET-Tests · **5/5** SQL-Suiten (RLS T1–T7, Dedup, Checklisten, Freeze P1–P5, Race R1–R4) · **51** Vitest · tsc sauber · beide Builds grün (Mock + Real)
- ✅ **Phase A abgeschlossen** (A1–A4), siehe unten
- ✅ Review-Runde 2026-07-09 davor: 3 Befunde behoben

## Review-Befunde 2026-07-09 (alle behoben + mutationsgetestet)
1. **BulkScheduler (ECHT, live-Repro):** Umterminierung einer bereits terminierten
   Aufgabe schlug fehl („Scheduled → Scheduled nicht erlaubt") — die Zustands-
   maschine kennt keine Selbstübergänge, aber Umterminierung ist ein
   Attribut-Update. Fix: explizite Reschedule-Ausnahme NUR für Scheduled;
   3 neue Tests inkl. Gegenprobe (Confirmed/InProgress/… bleiben gesperrt).
   Alle 182 Alt-Tests waren grün ⇒ echte Suitelücke, jetzt geschlossen.
2. **Frontend-Parität Defects:** Mock + UI erlaubten JEDEN Statusübergang
   (open→done ohne Angebot, Reaktivierung aus done) — gegen das echte Backend
   409er. Fix: `lib/defectTransitions.ts` spiegelt die DefectStateMachine,
   Mock wirft, UI bietet nur erlaubte Ziele an (terminal = Badge). +4 Vitest.
   Zusätzlich Tiebreak-Sortierung localeCompare → Codepoint (Backend: Ordinal).
3. **ICS-Escaping:** einsames `\r` (ohne `\n`) blieb roh im Output — illegales
   Steuerzeichen zerstört die ICS-Zeilenstruktur. Fix + Test (inkl. Nachweis,
   dass `\r\n` durch die Ersetzungskette kein Doppel-Escape bekommt).

## Bewusst NICHT als Fehler gewertet (geprüft, Entwarnung)
- WeeklyDigest „unbestätigt" zählt Scheduled-Tasks: korrekt, denn `Confirmed`
  ist ein eigener Status — Scheduled = terminiert-aber-unbestätigt.
- ProtocolCompletionService: ECHTER paralleler Doppel-Complete (nicht Retry)
  liefe in den Freeze-Trigger und erhielte einen Fehler. Akzeptiert:
  Sicherheit vor Komfort; der EF-Adapter übersetzt den Triggerfehler in 409.
- CsvExport-Apostroph vor `-`: dokumentierter Injection-Trade-off (ADR-Notiz).

---

# DER PLAN — vom heutigen Stand zur arbeitsfähigen Software

**Definition „arbeitsfähig":** Ein SHK-Betrieb kann sich registrieren, Kunden/
Objekte/Anlagen anlegen, Wartungspläne führen, Aufgaben terminieren, mobil
Protokolle mit Unterschrift abschließen, PDFs erhalten, Erinnerungen versenden
— gegen eine ECHTE Datenbank, hinter echter Auth, deploybar per Docker Compose.

**Lagebild:** Domänen- und Anwendungslogik sind fertig und testhart (186 Tests).
Was fehlt, ist ausschließlich die VERDRAHTUNG: EF-Adapter für die Ports, API-
Endpoints, Auth, Frontend-Umstellung Mock→HTTP, Jobs, PDF, Deploy. Nichts davon
ist fachliches Neuland — es ist Infrastruktur um einen fertigen Kern.

## Phase A — Restarbeiten OHNE NuGet (in dieser Sandbox machbar) ✅ ABGESCHLOSSEN 2026-07-09
- [x] **A1 WeeklyDigestService**: gegen `IWeeklyDigestDataPort` + `IInternalMailSender`
      verdrahtet. Entscheidung „leerer Digest wird dennoch gesendet" (beruhigende
      Montags-Mail) zentral im Service, mutationsgetestet. 5 Orchestrierungs-Tests.
- [x] **A2 Property/Asset-Edit-UI**: `AnlageBearbeitenFormular` in `AnlagenZeile`
      ergänzt — alle Asset-Felder editierbar, partielles Update erhält Zuordnung.
      (Objekt-Edit existierte bereits; nur Anlagen-Edit fehlte.)
- [x] **A3 API-Vertragsdokument**: `docs/api-contract.md` — jeder Endpoint aus
      Service ODER Frontend-Typ abgeleitet, gegen Code verifiziert. **Alle 5 vormals
      offenen B-Entscheidungen jetzt ENTSCHIEDEN** (bulk-assign/schedule als zwei
      Vorgänge; Refresh-Token HttpOnly-Cookie; DTO-Mapping handschriftlich;
      Plan-PUT-Antwort; Defect-Aggregat additiv). Phase B = reine Umsetzung.
- [x] **A4 Frontend-API-Schalter**: `src/api/http/{client,httpApis}.ts`,
      `VITE_API_MODE=real` schaltet Mock→HTTP. tsc + beide Builds grün.
      Real-Bundle kleiner (Mock wird tree-shaked). Integrationstest = Phase C.
      Befund gefixt: `erasableSyntaxOnly` verbot Parameter-Properties in ApiError.
- [x] **CI-Workflow gehärtet** (`.github/workflows/ci.yml`): ECHTER Befund —
      referenzierte `Wartungsmanager.sln` existiert nicht (Datei ist `.slnx`).
      Korrigiert + expliziter `dotnet restore` vorangestellt (sonst scheitert der
      EF-Build vor dem Paket-Download). Frontend-Job um `tsc --noEmit` und
      `VITE_API_MODE=real`-Build erweitert. **Die CI ist damit das Sicherheitsnetz
      für Phase B** — sie baut Wm.Api/Wm.Infrastructure mit NuGet-Zugang, den die
      Sandbox nicht hat (heute erneut empirisch bestätigt: api.nuget.org → 403).

## Phase A — Restarbeiten OHNE NuGet — (Original-Checkliste, erledigt)
- [ ] **A1 WeeklyDigestService**: Digest-Logik (fertig, getestet) als Application-
      Service gegen Port verdrahten (Muster: ReminderPlanningService). ~1 Slice.
- [ ] **A2 Property/Asset-Edit-UI**: dokumentierte Lücke schließen —
      updateProperty/updateAsset existieren im Mock, Formulare fehlen.
- [ ] **A3 API-Vertragsdokument**: `docs/api-contract.md` — alle Endpoints mit
      Route, DTO, Statuscodes aus den vorhandenen Services ableiten. Das ist die
      Blaupause für Phase B und verhindert Ad-hoc-Design unter NuGet-Zeitdruck.
- [ ] **A4 Frontend-API-Schalter**: `src/api/index.ts` bekommt einen ENV-Schalter
      Mock↔HTTP (`VITE_API=mock|http`), HTTP-Implementierung gegen A3-Vertrag
      geschrieben (kompiliert & typgeprüft; Integrationstest erst Phase C).

## Phase B — EF-Adapter + API (BRAUCHT NuGet: lokale Maschine oder CI)
> **Verifikationsmodus (Weg B gewählt):** Der Code hier wird gegen die vorhandenen
> Interfaces/Verträge geschrieben und ist NICHT lokal kompiliert (NuGet-403).
> Die GitHub-CI (`.github/workflows/ci.yml`, Backend-Job) baut+restored die
> EF-Projekte und ist die Verifikationsinstanz. **Nach jedem Push CI-Status prüfen.**
> Was HIER testbar war, wurde getestet (z. B. `ToSnake` isoliert, 20 Fälle grün).

Reihenfolge strikt, jede Nummer endet grün (in der CI):
- [x] **B1 Restore + Pins**: `Wm.Infrastructure.csproj` — Npgsql.EFCore **10.0.2**,
      Microsoft.EntityFrameworkCore.Design **10.0.4** (recherchiert 2026-07-09,
      stabile Releases). Kein EFCore.NamingConventions (ADR-0003).
- [x] **B2 WmDbContext scharf**: `WmModelConfig.Apply` — snake_case (getestet),
      Singular-Tabellennamen, **ADR-0005: alle 8 Enums per HasConversion<string>**
      mit exakten DB-Textwerten inkl. Sonderfälle (InProgress→in_progress, Na→na).
      Strikte Rückkonvertierung (unbekannter DB-Wert wirft). `created_at` als
      DB-generiert markiert. In OnModelCreating vor dem Tenant-Filter verdrahtet.
      Tenant-Interceptors (transaktionslokales set_config) existierten bereits.
      ADR-0003 geschrieben. **CI-Verifikation ausstehend** (kompiliert erst mit EF).
- [ ] **B3 Integrationstest-Fundament (AP 1.3)**: xUnit + Testcontainers;
      Wm.Tests-Fälle portieren. **Erster Pflichttest: Enum-Roundtrip** jedes Werts
      gegen echtes PostgreSQL (beweist ADR-0005-Mapping) + Schema-Abgleich
      (findet EF alle Spalten?) + RLS-Verhalten über EF (ergänzt psql-Suite).
- [ ] **B4 Port-Adapter**: je ein EF-Adapter pro Port-Interface. Vertragspunkte
      aus `docs/api-contract.md` + Archiv beachten (InsertTasks respektiert
      ux_task_plan_duefrom_open; DeleteUnscheduledFuture nur status=due &
      due_from > ref; GetFeedUser org-übergreifend, dann strikt user-scoped;
      Soft-Delete im CustomerRepository per WHERE, NICHT als 2. QueryFilter).
- [ ] **B5 Auth (AP 2.1)**: Identity, JWT + Refresh-Rotation (Refresh als
      HttpOnly-Cookie, ADR im Vertrag §1), Registrierung legt Organization an.
- [ ] **B6 Endpoints**: exakt nach `docs/api-contract.md`; DTOs handschriftlich
      (`Dto.From(entity)`), nie Entities serialisieren; 409-Übersetzung; neuer
      schlanker `BulkAssignService` (§5, spiegelt mockTasks.bulkAssign).
- [ ] **B7 Hangfire-Jobs**: GenerateForPlan (alle aktiven Pläne), Reminder
      Planning→Send (Reihenfolge!), montags WeeklyDigest — je im Org-Scope.
- [ ] **B8 Mail-Versand**: SMTP-Adapter (dev: Mailpit), IEmailSender +
      IInternalMailSender implementieren. Testmodus-Default AN.

## Phase B — (Original-Notizen)

## Phase C — Durchstich & Härtung
- [ ] **C1 Frontend auf HTTP**: `VITE_API=http`, alle Seiten gegen echte API;
      Mock bleibt für Vitest bestehen (Parität weiterhin Pflicht).
- [ ] **C2 PDF (AP 8)**: Playwright/Chromium im Container; ProtocolHtmlDocument
      rendern → PDF; print-CSS-Punkte aus Archiv prüfen (footer je Seite,
      Umlaute/Fonts im Container). PDF an Protokoll speichern (Object Storage
      oder DB-bytea, Entscheidung als ADR-0006).
- [ ] **C3 ICS-Feed live**: Endpoint außerhalb Auth-Middleware, 404-einheitlich;
      DoD aus AP 5.3: echtes Google/Outlook-Abo gegen deployte URL testen.
- [ ] **C4 CSV-Import/Export-Endpoints**: Streaming-Response (Logik fertig).
- [ ] **C5 E2E-Kernpfad**: 1 Playwright-Test: Registrieren → Kunde → Anlage →
      Plan → Aufgabe terminieren → Protokoll abschließen → PDF-Download.
      Dieser eine Test IST die Definition von „arbeitsfähig".

## Phase D — Deploy (Hetzner)
- [ ] **D1 Docker-Images**: Api + Frontend (Caddy served static + reverse proxy),
      compose.prod.yml mit PG-Volume, Secrets via .env (nie committen).
- [ ] **D2 Migrationslauf**: wm_migrator-Rolle im Deploy-Schritt, App läuft als
      wm_app (Rollen-Trennung ist bereits in den Migrationen angelegt).
- [ ] **D3 Backups + TLS**: pg_dump-Cron auf Object Storage, Caddy Auto-HTTPS.
- [ ] **D4 Pilotbetrieb**: 1 echter Betrieb, Testmodus an, Feedbackschleife.

## Meilenstein-Gates (nach jeder Phase, KEIN Weiterschreiten ohne)
1. Alle Testebenen grün (dann inkl. Integrationstests aus B3)
2. Gesamt-Review nach je 3 abgeschlossenen Nummern (etablierte Kadenz)
3. NEXT.md-Statusblock + Commit + Archiv nach /mnt/user-data/outputs/

## Arbeitsteilung Sandbox ↔ lokale Maschine (WICHTIG)
Phase A läuft hier. **Phase B+ braucht NuGet** — nachweislich geblockt (403).
Optionen: (a) lokal auf deinem Rechner mit Claude Code, (b) CI-Pipeline baut
und testet (Workflow existiert), (c) Sandbox-Netzfreigabe für nuget.org.
Die Architektur (Ports & Adapters) wurde GENAU dafür gewählt: Phase B ist
mechanische Adapter-Arbeit gegen dokumentierte Verträge, kein Neu-Design.

## Festgehaltene Versionen (AP-0.1-Regel)
- .NET SDK 10.0.109 · PostgreSQL 16.14 · Node 22 · React 19.2.7 · Vite 8.1.x ·
  Tailwind 4.3.x · react-router-dom + @tanstack/react-query
- NuGet-Pins: OFFEN — bei B1 eintragen!

## Offene Entscheidungen
- ADR-0003 snake_case-Strategie (bei B2) · ADR-0004 Validierungslib (bei B6)
- ADR-0006 PDF-Ablage: Object Storage vs. bytea (bei C2)

## Sandbox-Betriebswissen
- PostgreSQL stirbt zwischen Tool-Aufrufen: `pg_ctlcluster 16 main start`
- SQL-Läufe IMMER via `run_tests.sh` (droppt DB) oder frisch migrieren —
  Tests seeden feste UUIDs und sind gegen eine benutzte DB NICHT idempotent
  (heutiger Stolperer beim Review, kein Code-Fehler)
- Alle psql-Schritte mit `timeout 30` wrappen
