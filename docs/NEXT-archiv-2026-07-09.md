# NEXT.md — Session-Übergabe (Stand: 2026-07-07)

## Verifiziert lauffähig (Stand letzte Session)
- ✅ 182 .NET · 5 SQL-Suiten · 47 Vitest · Build grün
- ✅ IcsFeedService (AP 5.3): Kalender-Feed OHNE Login über signierten Token. Trägt die komplette Sicherheitslast (Endpoint läuft außerhalb der Auth-Middleware): HMAC-Prüfung, tokenVersion-Widerruf-Abgleich, Tenant-Scope NUR aus validiertem Token-User, einheitliche Denied-Antwort (keine User-Enumeration). 9 Tests inkl. Fremdzugriff-Schutz + Widerruf; 2 Sicherheits-Mutationstests bestanden.
- 📌 PORT-VERTRAG ergänzt: IIcsFeedPort.GetFeedUserAsync darf org-übergreifend suchen (Feed ohne Tenant-Kontext), muss danach aber ausschließlich Daten dieses Users liefern.
- 📌 Offen (pure Logik ohne Service): WeeklyDigest → WeeklyDigestService als nächster Kandidat
- ✅ 173 .NET · 5 SQL-Suiten · 47 Vitest · Build grün
- 🔍 BESTANDSANALYSE-KORREKTUR: Frontend war weiter als angenommen (Heute.tsx, Protokoll.tsx, Verkaufschancen.tsx existieren bereits). Meine begonnene mockDefects-Dublette erkannt und vollständig zurückgenommen, BEVOR sie Schaden anrichtete.
- 🔧 ECHTER BEFUND behoben: Frontend listDefects() sortierte NUR nach Status und divergierte damit von der getesteten Backend-Priorisierung (DefectService: Schweregrad → Reparaturempfehlung). Angeglichen + Schweregrad-Badge in Verkaufschancen-UI ergänzt (war unsichtbar). 2 Regressionstests, per Rückbau verifiziert.
- 📌 VOLLSTÄNDIGE Frontend-Bestandsaufnahme jetzt in diesem Block: Seiten = Dashboard, Kunden, KundenDetail, Aufgaben, Heute, Protokoll, Verkaufschancen. Mocks = Store(Kunden), Assets, Tasks, Protocols.
- ✅ 173 .NET · 5 SQL-Suiten · 45 Vitest · Build grün
- ✅ 2 Application-Slices fertiggestellt+verifiziert: BulkSchedulingService (AP 5.2, nur Erfolge in 1 Transaktion) + DefectService/DefectStateMachine (AP 7.4, priorisierte Verkaufschancen-Pipeline)
- 🔧 WIEDERAUFGENOMMENE WIP: beim Sessionstart lag uncommitteter, NICHT kompilierender Code vor (Bug: current.Value statt current in DefectService). Committeter Stand 71ca245 war sauber (156 grün) — WIP gesichert, Bug gefixt, fehlende Defect-Tests ergänzt, alle 3 neuen Services mutationsgetestet
- 📌 DefectStatus/DefectSeverity folgen ADR-0005 (open/quoted/done/dismissed, low/medium/high)
- ✅ 156 .NET · 5 SQL-Suiten · 45 Vitest · Build grün
- ✅ 3 Application-Slices: ReminderPlanningService+ReminderSendService (AP 6.2, Planen≠Senden), ProtocolCompletionService (AP 7.3, lesende Idempotenz gegen Freeze-Trigger), Objekt-Edit-UI
- ✅ GESAMT-REVIEW nach 3 Phasen (9 Prüfpunkte): 1 echter Befund (Enum↔text-Mapping) → ADR-0005 + Port-Vertrag; Abbildung gegen alle DB-CHECKs verifiziert. Entwarnt: Decimal-Extremwerte (kein Exponent), HTML-Escaping vollständig (alle Nutzertextfelder via Esc/MetaRow), Ampel-Regel Frontend≡Backend, Template-Konstante zentral, keine Fake-Namespace-Kollision
- 🔍 2 Testlücken per Mutation gefunden+geschlossen: Testmodus-Mails-gegen-Limit (Reminder), Anker-Verschiebung (schon Runde 8)
- ✅ 139 .NET · 5 SQL-Suiten · 42 Vitest · Build grün
- ✅ ARCHITEKTUR: Application-Schicht als framework-freie Domänen-Services eingeführt (Clean Architecture / Ports & Adapters). NuGet ist in dieser Umgebung nachweislich geblockt (403) → Anwendungslogik gegen Interface-Ports statt EF, dadurch OHNE NuGet baubar+testbar. Der spätere EF-Adapter implementiert nur die Ports.
- ✅ MaintenancePlanService (AP 4.1-4.3): GenerateForPlan (idempotent), RecalculateAfterPlanChange (Regel 6: unterminierte Zukunft löschen, terminierte behalten), OnTaskCompleted (last_completed_on → Folgezyklus). TaskStatusService (AP 5.1).
- ✅ In-Memory-Fakes bilden DB-Invarianten nach (Unique-Index, Lösch-Filter) — Service-Tests prüfen dieselbe Semantik wie PostgreSQL.
- ✅ Frontend: Wartungsplan-Karte an der Anlage (AP 4.1) mit Katalog-Intervall-Vorschlag, Deaktivierung; Mock-Validierung spiegelt DB-CHECKs (Intervall 1-120, Monat 1-12).
- 🔍 SELBSTKORREKTUR: (1) FAIL war fehlerhafte Test-ERWARTUNG (12M-Folgetermin lag außerhalb Horizont) — Arithmetik verifiziert, Test korrigiert. (2) Mutationstest deckte auf, dass der Abschluss-Test auch OHNE SetLastCompletedOn grün blieb — gezielten Anker-Verschiebungs-Test ergänzt, Mutation danach korrekt rot.

## PORT-VERTRAG für den späteren EF-Adapter (Infrastructure, sobald NuGet)
- ⚠️ PFLICHT (ADR-0005): ALLE Enums per .HasConversion<string>() mappen — DB-Spalten
  sind text+CHECK, EF-Default (int) würde brechen. Abbildungstabelle in ADR-0005.
- IMaintenancePlanRepository / IMaintenanceTaskRepository / IClock in Wm.Domain/Maintenance/Application/Ports.cs
- InsertTasksAsync MUSS ux_task_plan_duefrom_open respektieren (Konflikt = überspringen)
- DeleteUnscheduledFutureTasksAsync: nur status=due mit due_from > referenceDate
- Alle Aufrufe laufen im Tenant-Scope (RLS); Ports führen KEINE organization_id
- ✅ Frontend: Anlagenakte-Vertikale (AP 3.2/3.3) — Kunden-Detailseite mit Objekt-Karten, Räumen (Inline-Add), Anlagen inkl. Katalog-Picker (Umlaut-tolerante Suche, Intervall-Vorschlag). CustomersApi um get(id) erweitert. 25/25 Vitest (4 Dateien)
- ⚠️ Bewusste Deckungslücke: Property/Asset-UPDATE nicht verdrahtet (nur Create) — updateProperty/updateAsset existieren im Mock, aber ohne UI-Formular; im Unterschied zu Kunden.tsx (dort vollständig). Nachtrag, falls als Nächstes gebraucht.
- ⚠️ TECHNISCHE SCHULD dokumentiert im Code (mockAssets.ts): Katalogliste ist Handkopie aus Migration 004 — entfällt automatisch mit echtem Backend-Endpoint, bis dahin manuell synchron halten
- 🔍 Mutationstest deckte echte Testlücke auf: ß-Normalisierung war ungetestet (kein Katalogname enthält ß) — Test ergänzt, Mutation danach korrekt rot
- ✅ 126/126 .NET-Tests: + Protokoll-HTML-Renderer (AP 8.1 Schritt 3) im Documents-Modul
- ✅ Renderer-Garantien getestet: Hash-Konsistenz by design (View-Model = ProtocolHash.ProtocolItemContent, Fußzeilen-Hash echt, deutsche Messwert-Anzeige ≡ Kanonik), Dokumentfälschungs-Escaping (Mutation verifiziert), SSRF-Härtung (nur data:-URIs, SVG abgelehnt, 2-MB-Wächter), Graustufen-Symbole, „Kunde nicht anwesend"-Logik
- ✅ Demo: dotnet run --project tests/Wm.Tests -- demo <pfad> erzeugt Beispiel-Protokoll mit echtem Hash; Struktur per HTML-Parser verifiziert
- 📌 Offen für Phase 8 (braucht NuGet/Docker): Playwright-Anbindung, print-CSS auf echtem Chromium prüfen (bes. footer position:fixed je Seite), Umlaute/Fonts im Container
- ✅ 115/115 .NET · 5 SQL-Suiten grün (Migrationen 001–009) · 14 Vitest · Build grün
- ✅ Migration 009: Race-Condition im Freeze-Trigger gefixt (FOR SHARE) — Race zuvor LIVE bewiesen (paralleler Autosave überschrieb Messwert nach complete), danach permanenter Zwei-Sessions-Test db/tests/protocol_race_test.sh mit harten Assertions (Exit-Code, Blockierdauer ≥1s, Endwert)
- ✅ Review-Fixes: BulkScheduler-Duplikat-TaskIds (rot→grün), CsvReader-Datenverlust-Warnung bei überzähligen Spalten, DROP DATABASE WITH (FORCE), Frontend (OFFEN-Konstante, deutsche Fehlertexte, Pagination-Klemmung)
- ✅ Entity-Nachzug: Notification, ChecklistTemplate/Item, Protocol/ProtocolItem (mit ToContent()-Brücke zur Hash-Kanonisierung), Defect + DbSets — SQL↔EF-Lücke geschlossen
- ✅ NEU: CSV-Export (AP 10.1) mit UTF-8-BOM, Streaming (lazy, 1-Mio-Test), RFC-4180-Roundtrip durch eigenen Reader, FORMEL-INJECTION-Härtung (Sicherheitslücke, die der Plan nicht nennt — ADR-Notiz: Apostroph-Trade-off)
- ⚠ Bekanntes Sandbox-Verhalten: PostgreSQL stirbt zwischen Tool-Aufrufen — vor jedem SQL-Lauf pg_ctlcluster starten
- ✅ 104/104 .NET-Tests (Korrektur: hatte zunächst fälschlich 112 notiert): + BulkScheduler (AP 5.2, Teilfehler-Report, Intra-Batch-Konflikte) + WeeklyDigest (AP 6.2 Nr. 6, zentrale Zählregeln)
- ✅ Frontend: Aufgaben-/Planungsliste (Filter Status/Monat/PLZ, Mehrfachauswahl, Bulk-Zuweisung mit Teilfehler-Anzeige, Ampel-Plakette) + Dashboard-Kacheln „Fällig/Überfällig"; Vitest 14/14; Ampel-Regeln = 1:1 WeeklyDigest-Regeln
- 📌 Vertrag Frontend↔Backend dokumentiert im Code: tasksApi.bulkAssign spiegelt BulkScheduler.Apply (Teilfehler brechen nie ab; nur due/postponed/scheduled zuweisbar)
- ✅ 91/91 .NET-Tests + SQL-Suite (Migrationen 001–008, inkl. Freeze-Tests P1–P5, Audit-Härtung T7)
- ✅ Fable-5-Review-Runde: 4 Befunde gefunden & behoben — (1) PreferredMonth-Validierungslücke, (2) Reminder-Dedup innerhalb eines Laufs, (3) fehlendes using in TenantContext.cs (⚠️ erst mit NuGet-Restore kompilier-verifizierbar), (4) Audit-Log-Org-Spoofing → Migration 007
- ✅ Neu: ProtocolHash (kanonisches JSON + SHA-256), MeasurementParser (Komma/Punkt), Freeze-Trigger (Migration 008), ScheduleConflicts (halboffene Intervalle)
- 📌 Design-Entscheidung: complete-Endpoint muss Idempotenz LESEND lösen (Freeze-Trigger blockt jedes UPDATE nach Abschluss); Korrekturen künftig via Storno+Neuprotokoll — nie Entsperren
- ✅ 71/71 .NET-Tests: + ICS-Feed-Generator (RFC-5545-Folding/Escaping/UTC) + HMAC-Feed-Token mit Versions-Widerruf (AP 5.3)
- ✅ SQL-Suite erweitert: Migration 006 (Checklisten) + Tests C1–C4 grün — 6 System-Vorlagen mit Katalog-Verknüpfung
- ✅ Frontend: Kunden-CRUD (Suche/Pagination/Formular/Soft-Delete) gegen Mock-API, Vitest 6/6, Build grün
- 📝 TODO: Checklisten-Vorlagen für restliche ~9 Katalogtypen; ADR zu Feed-Token-Design (HMAC+Version statt Token-Tabelle) schreiben
- 📝 Offenes AP-5.3-DoD: ICS-Feed mit echtem Google/Outlook-Abo testen (braucht deployte URL)

## Ältere Stände
- ✅ 62/62 .NET-Tests grün: TaskGeneration, Zustandsmaschine, CSV-Import (AP 3.4 Kern), Erinnerungs-Engine (AP 6.2 Kern)
- ✅ SQL-Suite gegen PG 16: RLS-Isolationstest 6/6 + Notification-Dedup-Test 3/3 (Migrationen 001–005)
- ✅ 9 EF-fähige Entity-Klassen in Wm.Domain, WmDbContext mit DbSets vorbereitet

## Ältere verifizierte Stände
- ✅ `db/tests/run_tests.sh` gegen PostgreSQL 16: Migrationen 001–004 + RLS-Isolationstest, 6/6 PASS (T1–T6)
- ✅ `dotnet run --project backend/tests/Wm.Tests`: 35/35 Tests grün (TaskGeneration AP 4.2 + Zustandsmaschine AP 5.1)
- ✅ Testsuite per Mutationstest verifiziert (absichtlicher Logikfehler → 13 FAILs, Exit 1)
- ✅ Frontend `npm run build` grün; Walking Skeleton E2E: /health → Vite-Proxy → UI

## Festgehaltene Versionen (AP-0.1-Regel)
- .NET SDK 10.0.109 · PostgreSQL 16.14 · Node 22 · React 19.2.7 · Vite 8.1.1 · Tailwind 4.3.2 · react-router-dom + @tanstack/react-query (Stand npm install 2026-07-07)

## Nächster Schritt (Umgebung MIT NuGet-Zugang nötig)
1. `cd backend && dotnet restore` — Wm.Infrastructure/Wm.Api referenzieren Npgsql.EFCore (Version pinnen, hier notieren!)
2. WmDbContext: Entities existieren bereits (Wm.Domain, Module Crm/Assets/Identity/Maintenance) — nur noch snake_case-Mapping konfigurieren (ADR-0003) und Interceptors in Program.cs einkommentieren
3. Integrationstest-Fundament AP 1.3: xunit + Testcontainers nachziehen; Tests aus Wm.Tests nach xUnit portieren (Assert-API ist kompatibel benannt)
4. Danach AP 2.1 (Identity + JWT + Refresh-Rotation)

## Offene Entscheidungen
- ADR-0003: snake_case via EFCore.NamingConventions vs. explizite Konfiguration (bei Schritt 2 entscheiden)
- ADR-0004: FluentValidation vs. DataAnnotations (bei AP 3.1)

## Bewusste Abweichungen / Notizen
- Wm.Tests ist vorerst ein dependency-freier Konsolen-Runner (Sandbox ohne NuGet) — xunit-portabel strukturiert
- TaskGeneration Regel 5 präzisiert: vergangene Zyklusmonate werden in ganzen Intervallschritten vorgespult (kein Nachholer-Spam); Konsequenz für Bestandsimporte im XML-Doc der Funktion dokumentiert
- Zustandsmaschine: in_progress→cancelled bewusst verboten, failed→scheduled (Neuanlauf) erlaubt — bei AP 5.1 mit Pilotfeedback prüfen
