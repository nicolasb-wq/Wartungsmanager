# PRÜFABDECKUNG — Totalprüfung v2 (2026-07-27)

Jede versionierte Quelldatei aus `git ls-files` (ohne generierte/binäre). Ein Häkchen steht nur,
wenn der Durchgang die Datei wirklich gelesen/ausgeführt hat.

## Ehrliche Abdeckungs-Zusammenfassung (Stand: Etappe A, Pässe 1–5)

- **Backend (`backend/src/**`) + Migrationen (`db/migrations/**`):** in EINER Lesung mit drei
  Brillen (P1 Logik, P2 Sicherheit, P3 Daten) durch vier Tiefenprüfungen **vollständig** erfasst;
  P4 durch grüne Testsuiten ausgeführt; P5 Familien-Mustersuche gelaufen. `⚠️` = Fund in
  `FEHLERLISTE.md` (alle behoben).
- **SQL-/Integrations-Tests:** strukturell gesichtet und **ausgeführt** (grün) → P4 ✅.
- **Frontend (`frontend/src/**`):** **Zyklus-1-Tiefenprüfung ABGESCHLOSSEN** (v4, 2026-07-27):
  gesamte Fläche paketweise durch 5 Subagenten (pages ×2, api, lib, components+auth) durch die
  Brillen Logik/Sicherheit/Daten. 43 Funde → alle mit Endzustand in `FEHLERLISTE.md` (Abschnitt
  „Zyklus 1 — Frontend-Tiefenprüfung"): 1 kritisch (Tenant-Isolation) + Hoch/Mittel/Leicht
  **behoben**, wenige **kein-Fehler** (verifiziert unkritisch) bzw. **entscheidung-nötig**
  (Client-Fehler-Telemetrie). P4 grün (Vitest 250, `tsc -b`).
- **`deploy/`, `frontend/android`, `frontend/ios`, `docs/`:** noch nicht v2-tief geprüft
  (Android/iOS: Etappe D/E; Deploy: Etappe F).

Legende: `☐` offen · `✅` geprüft ohne Fund · `⚠️` Fund (behoben) · `—` nicht anwendbar · `▶` teils.

### (Projektwurzel)  (17)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `.claude/rules/ui-design.md` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `.dockerignore` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `.editorconfig` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `.github/workflows/ci.yml` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `.gitignore` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `CLAUDE.md` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `NEXT.md` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `README.md` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `WINDOWS.md` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `Wartungsmanager-starten.bat` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `Wartungsmanager-stoppen.bat` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `backend/Wartungsmanager.slnx` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `backend/tools/render-pdf.mjs` | ⚠️ | ✅ | ✅ | ✅ | ✅ |
| `dev-down.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `dev-up.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `docker-compose.yml` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `run-all-tests.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |

### backend/src/Wm.Api  (42)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `backend/src/Wm.Api/Assets/AssetDtos.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Api/Assets/AssetEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Assets/PlanEndpoints.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Api/Audit/AuditEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Auth/AuthEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Auth/TenantClaimMiddleware.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Common/ClientVersion.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Common/DomainExceptionHandler.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Common/EnumWire.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Common/HttpActor.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Common/Paging.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Common/SearchNormalization.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Common/Validation.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Crm/CsvEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Crm/CustomerDtos.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Crm/CustomerEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Defects/DefectEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Feed/FeedEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Inventory/MaterialEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Jobs/JobEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Program.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Protocols/PdfEndpoint.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Protocols/ProtocolDtos.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Protocols/ProtocolEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Reports/ReportsEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Reschedule/RescheduleEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Sales/ContractEndpoints.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Api/Sales/DocumentEmail.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Sales/InvoiceEndpoints.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Api/Sales/QuoteEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Tasks/TaskDtos.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Tasks/TaskEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Technicians/TechnicianMessageEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Technicians/TechnicianOverviewEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Users/CompanyEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Users/LegalEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Users/MeEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Users/OrgDeletionEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Users/OrgSettingsEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Users/UserEndpoints.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/Wm.Api.csproj` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Api/appsettings.Development.json` | ✅ | ✅ | ✅ | ✅ | ✅ |

### backend/src/Wm.Domain  (52)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `backend/src/Wm.Domain/Assets/Asset.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Audit/AuditLog.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Common/ITenantEntity.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Common/WmZone.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Crm/Customer.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Crm/Export/CsvExport.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Crm/Import/CsvReader.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Crm/Import/CustomerImport.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Crm/Property.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Crm/RetentionPolicy.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Documents/Application/Ports.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Documents/Application/ProtocolCompletionService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Documents/ContractHtmlDocument.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Documents/InvoiceHtmlDocument.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Documents/ProtocolHtmlDocument.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Documents/QuoteHtmlDocument.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Identity/AppUser.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Identity/Organization.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Identity/RefreshToken.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Inventory/Material.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Application/BulkAssignService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Application/BulkSchedulingService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Application/CustomerRescheduleService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Application/DefectService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Application/IcsFeedService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Application/MaintenancePlanService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Application/Ports.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Application/TaskStatusService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/BulkScheduler.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Checklists.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/DefectStateMachine.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Entities.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/IcsCalendar.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Protocol.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/ProtocolHash.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/RescheduleToken.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/ScheduleConflicts.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/TaskGeneration.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/TaskStateMachine.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/TechnicianWorkload.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Maintenance/Types.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Messaging/Application/Ports.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Messaging/Application/ReminderServices.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Messaging/Notification.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Messaging/ReminderPlanner.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Messaging/TechnicianMessage.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Messaging/WeeklyDigest.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Sales/Export/InvoiceCsvExport.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Sales/Invoice.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Sales/Quote.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Sales/ServiceContract.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Domain/Wm.Domain.csproj` | ✅ | ✅ | ✅ | ✅ | ✅ |

### backend/src/Wm.Infrastructure  (53)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `backend/src/Wm.Infrastructure/Adapters/BulkAssignEfAdapter.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Adapters/CustomerRescheduleEfAdapter.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Adapters/DefectEfAdapter.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Adapters/IcsFeedEfAdapter.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Adapters/MaintenanceEfAdapters.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Adapters/MessagingEfAdapters.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Adapters/ProtocolEfAdapter.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Audit/AuditLogger.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Auth/AuthService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Auth/CompanyProfileService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Auth/LegalTextsService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Auth/OrgDeletionService.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Auth/OrgSettingsService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Auth/TokenService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Auth/UserService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Billing/ContractBillingService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Billing/ContractReminderService.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Common/WmTime.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/DependencyInjection.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Jobs/MaintenanceJobs.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Jobs/OrgEnumerator.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Mail/DocumentMailService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Mail/InvoiceReminderService.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Mail/MailSenders.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Mail/MailTransport.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Pdf/ContractPdfService.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Pdf/CustomerExportHtmlDocument.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Pdf/InvoicePdfService.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Pdf/ProtocolPdfRenderer.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Pdf/ProtocolPdfService.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Pdf/QuotePdfService.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Persistence/OrgCounters.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Persistence/Tx.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Persistence/WmDbContext.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Persistence/WmModelConfig.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/AssetsRepository.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/CustomerExport.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/CustomerImportRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/CustomerRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/DefectQueryRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/InvoiceRepository.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/MaterialRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/MeRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/PlanRepository.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/ProtocolRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/QuoteRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/ReportsRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/ServiceContractRepository.cs` | ⚠️ | ✅ | ⚠️ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/TaskQueryRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/TechnicianMessageRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Repositories/TechnicianOverviewRepository.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Tenancy/TenantContext.cs` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `backend/src/Wm.Infrastructure/Wm.Infrastructure.csproj` | ✅ | ✅ | ✅ | ✅ | ✅ |

### backend/tests/Wm.IntegrationTests  (70)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `backend/tests/Wm.IntegrationTests/Api/ApiVersioningTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/AssetEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/AssetMergeTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/AuditEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/AuthTransportTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/BetriebLoeschenTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/CompanyEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/ContractAssetsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/ContractBillingTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/ContractDoppelabrechnungTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/ContractEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/ContractPdfEndpointTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/CorsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/CustomerEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/DefectFeedCsvEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/DocumentEmailTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/DunningEndpointTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/GdprAnonymizeTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/GdprExportTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/InvoiceByCustomerTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/InvoiceEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/InvoiceExportEndpointTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/InvoiceMaterialTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/InvoicePdfEndpointTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/JobEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/KundenExportRechteTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/LegalEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/MailAusfallTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/MandantenAngriffTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/MaterialEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/OpenItemsEndpointTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/OrgSettingsEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/PasswortResetTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/PaymentEndpointTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/PdfEndpointTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/PdfNichtVerfuegbarTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/ProtocolEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/ProxyAndHealthTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/QuoteEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/QuotePdfEndpointTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/RateLimitTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/ReportsEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/RescheduleEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/RetentionTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/RoleAuthorizationTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/TaskEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/TaskRescheduleTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/TechnicianMessageEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/TechnicianOverviewEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/UserEndpointsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/VerschiebeLinkTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Api/WmApiFactory.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/AuthServiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/BulkSchedulingAdapterTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/CustomerExportHtmlDocumentTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/CustomerRescheduleAdapterTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/EmailSenderLinkTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/EnumRoundtripTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/GlobalUsings.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/IcsFeedAdapterTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/MaintenanceAdapterTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/MaintenanceJobsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/MessagingAdapterTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/PostgresFixture.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/ProtocolDefectAdapterTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/RlsThroughEfTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/SchemaMappingTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/SmtpMailTransportTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/TestData.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.IntegrationTests/Wm.IntegrationTests.csproj` | ✅ | — | — | ✅ | ▶ |

### backend/tests/Wm.Tests  (35)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `backend/tests/Wm.Tests/Assert.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/BulkAssignServiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/BulkSchedulerTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/BulkSchedulingServiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ContractHtmlTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/CsvExportTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/CsvImportTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/DefectServiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/DemoDocument.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/Fakes/InMemoryMaintenance.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/IcsFeedServiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/IcsTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/InvoiceCsvExportTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/InvoiceHtmlTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/InvoiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/MaintenancePlanServiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/Program.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ProtocolCompletionTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ProtocolHashTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ProtocolHtmlTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/QuoteHtmlTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/QuoteTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ReminderServiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ReminderTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/RescheduleTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/RescheduleWiderrufTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ScheduleConflictTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ServiceContractTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/TaskGenerationTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/TaskStateMachineTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/TechnicianWorkloadTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/WeeklyDigestServiceTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/WeeklyDigestTests.cs` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/Wm.Tests.csproj` | ✅ | — | — | ✅ | ▶ |
| `backend/tests/Wm.Tests/ZeitzonenGrenzeTests.cs` | ✅ | — | — | ✅ | ▶ |

### db/migrations  (56)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `db/migrations/001_core_schema.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/002_rls_infrastructure.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/003_rls_policies.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/004_maintenance.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/005_notifications.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/006_checklists.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/007_audit_policy_fix.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/008_protocols.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/009_freeze_race_fix.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/010_reminder_settings_feed.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/011_auth.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/012_protocol_item_defect_draft.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/013_job_org_enumeration.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/014_protocol_pdf.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/015_protocol_signature.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/016_fk_indexes.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/017_technician_no_overlap.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/018_audit_activity.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/019_hangfire_schema.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/020_technician_overlap_active.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/021_defect_photo.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/022_defect_photo_binary.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/023_drop_defect_photo_data_url.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/024_asset_offline_write.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/025_defect_photos_multi.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/026_gdpr_anonymize.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/027_gdpr_audit_redaction.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/028_reminder_lead_days_list.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/029_reschedule_request.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/030_technician_message.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/031_protocol_photo_assign.sql` | ⚠️ | ⚠️ | ⚠️ | ✅ | ✅ |
| `db/migrations/032_technician_message_read.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/033_weekly_capacity.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/034_quote.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/035_company_profile.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/036_invoice.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/037_inventory.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/038_invoice_material.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/039_legal_texts.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/040_dunning.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/041_invoice_payment.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/042_service_contract.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/043_service_contract_asset.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/044_service_contract_discount.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/045_service_contract_renewal_reminder.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/046_service_contract_price_index.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/047_anonymize_cancel_contracts.sql` | ⚠️ | ⚠️ | ⚠️ | ✅ | ✅ |
| `db/migrations/048_billing_scan_indexes.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/049_audit_insert_check.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/050_audit_insert_restore_system_events.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/051_invoice_contract_period.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/052_reschedule_token_revocation.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/053_org_deletion.sql` | ⚠️ | ⚠️ | ⚠️ | ✅ | ✅ |
| `db/migrations/054_anonymize_customer_reentrant.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/055_unique_plan_and_invoice_quote.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `db/migrations/056_photo_freeze_for_share.sql` | ✅ | ✅ | ✅ | ✅ | ✅ |

### db/tests  (10)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `db/tests/audit_append_only_test.sql` | ✅ | — | — | ✅ | ▶ |
| `db/tests/auth_rls_test.sql` | ✅ | — | — | ✅ | ▶ |
| `db/tests/checklist_test.sql` | ✅ | — | — | ✅ | ▶ |
| `db/tests/gdpr_anonymize_test.sql` | ✅ | — | — | ✅ | ▶ |
| `db/tests/notification_dedup_test.sql` | ✅ | — | — | ✅ | ▶ |
| `db/tests/protocol_freeze_test.sql` | ✅ | — | — | ✅ | ▶ |
| `db/tests/protocol_race_test.sh` | ✅ | — | — | ✅ | ▶ |
| `db/tests/rls_isolation_test.sql` | ✅ | — | — | ✅ | ▶ |
| `db/tests/run_tests.sh` | ✅ | — | — | ✅ | ▶ |
| `db/tests/schedule_overlap_test.sql` | ✅ | — | — | ✅ | ▶ |

### deploy  (21)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `deploy/.env.example` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/Caddyfile` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/Dockerfile.api` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/Dockerfile.backup` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/Dockerfile.frontend` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/PILOT.md` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/README.md` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/api-entrypoint.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/api.package.json` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/backup-crypt-drill.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/backup.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/compose.local.yml` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/compose.prod.yml` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/migrate.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/offsite-sync.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/pg-init-replication.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/pitr-drill.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/preflight.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/restore-drill.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/restore.sh` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `deploy/smoke-test.mjs` | ✅ | ✅ | ✅ | ✅ | ✅ |

### docs  (93)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `docs/ANDROID-RELEASE.md` | ▶ | — | — | — | ☐ |
| `docs/DISASTER-RECOVERY.md` | ▶ | — | — | — | ☐ |
| `docs/HOWTO-migrations.md` | ▶ | — | — | — | ☐ |
| `docs/HOWTO-neues-feature.md` | ▶ | — | — | — | ☐ |
| `docs/IOS-RELEASE.md` | ▶ | — | — | — | ☐ |
| `docs/NEXT-archiv-2026-07-09.md` | ▶ | — | — | — | ☐ |
| `docs/SECURITY-REVIEW-auth-2026-07-21.md` | ▶ | — | — | — | ☐ |
| `docs/api-contract.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0001-stack.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0002-sql-first-rls.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0003-snake-case-mapping.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0004-validierung.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0005-enum-string-mapping.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0006-pdf-ablage.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0007-auth.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0008-job-org-enumeration.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0009-signatur-abschluss.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0010-container-strategie.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0011-techniker-overlap-aktive-buchungen.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0012-mangelfoto-data-url.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0013-dev-up-einheitlicher-migrationspfad.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0014-rollen-policy-mutationen.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0015-erinnerungen-auf-knopfdruck.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0016-offline-erfassung-outbox.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0017-capacitor-android-huelle.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0018-app-auth-transport.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0019-offline-start-reconciliation.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0022-mangelfoto-binaer.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0023-offline-anlagen-merge.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0024-web-offline-reload.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0025-dsgvo-anonymisierung.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0026-umterminieren-per-klick.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0027-accessibility-pass.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0028-e2e-regressions-suite.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0029-dsgvo-auskunft-export.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0030-audit-pii-redaktion.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0031-security-review-neue-flaechen.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0032-top-level-testrunner.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0033-umterminieren-offline.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0034-screenreader-pass.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0035-datenaufbewahrung-retention.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0036-error-boundary.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0037-einzel-terminieren-offline.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0038-retention-reminder.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0039-globaler-offline-indikator.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0040-batch-terminierung-offline.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0041-wochendigest-retention-zeile.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0042-dsgvo-auskunft-als-pdf.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0043-wochendigest-vorschau.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0044-bulk-zuweisen-offline.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0045-geraete-tauglichkeit-safe-area.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0046-ios-huelle.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0047-kalender-ein-klick-abo.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0048-staffel-erinnerungen.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0049-login-loses-verschieben.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0050-plz-naehe-vorschlaege.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0051-techniker-uebersicht.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0052-techniker-nachrichten.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0053-wartungsfotos-teil.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0054-sprache-zu-text.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0055-wartungsfotos-offline.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0056-nachrichten-lesestand-pro-nutzer.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0057-auslastung-soll-kapazitaet.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0058-plz-naehe-zweistufig.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0059-einsatzplan.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0060-angebote.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0061-angebot-pdf.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0062-betriebsangaben-absender.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0063-rechnungen.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0064-rechnung-pdf.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0065-auswertungen.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0066-lager.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0067-material-auf-rechnung.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0068-rechtstexte.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0069-beleg-per-email.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0070-mahnwesen.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0071-zahlungen.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0072-umsatz-nach-zahlung.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0073-rechnungs-csv-export.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0074-kundenakte-finanzsicht.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0075-sammel-mahnung.md` | ▶ | — | — | — | ☐ |
| `docs/decisions/ADR-0076-wartungsvertraege.md` | ▶ | — | — | — | ☐ |
| `docs/design/SPEC.md` | ▶ | — | — | — | ☐ |
| `docs/design/studie.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/FEHLERLISTE.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/GERAETE-CHECKLISTE.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/GO-LIVE.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/IOS-UEBERGABE.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/RELEASE-STATUS.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/STATUSBERICHT.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/TESTPROTOKOLL.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/VERBESSERUNGEN.md` | ▶ | — | — | — | ☐ |
| `docs/pruefbericht/ZWEITPRUEFUNG.md` | ▶ | — | — | — | ☐ |

### frontend (Wurzel)  (14)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `frontend/.gitignore` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/.oxlintrc.json` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/README.md` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/capacitor.config.ts` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/index.html` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/package.json` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/public/manifest.webmanifest` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/public/sw.js` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/scripts/gen-icons.mjs` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/scripts/inject-sw-precache.mjs` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/tsconfig.app.json` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/tsconfig.json` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/tsconfig.node.json` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/vite.config.ts` | ☐ | ☐ | ☐ | ☐ | ☐ |

### frontend/android  (27)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `frontend/android/.gitignore` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/.gitignore` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/build.gradle` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/capacitor.build.gradle` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/proguard-rules.pro` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/androidTest/java/com/getcapacitor/myapp/ExampleInstrumentedTest.java` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/AndroidManifest.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/java/de/wartungsmanager/app/MainActivity.java` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/drawable-v24/ic_launcher_foreground.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/drawable/ic_launcher_background.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/layout/activity_main.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/mipmap-anydpi-v26/ic_launcher.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/mipmap-anydpi-v26/ic_launcher_round.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/values/ic_launcher_background.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/values/strings.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/values/styles.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/xml/data_extraction_rules.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/main/res/xml/file_paths.xml` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/app/src/test/java/com/getcapacitor/myapp/ExampleUnitTest.java` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/build.gradle` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/capacitor.settings.gradle` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/gradle.properties` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/gradle/wrapper/gradle-wrapper.properties` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/gradlew` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/gradlew.bat` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/settings.gradle` | ☐ | ☐ | ☐ | ☐ | ☐ |
| `frontend/android/variables.gradle` | ☐ | ☐ | ☐ | ☐ | ☐ |

### frontend/e2e  (34)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `frontend/e2e/a11y-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/angebote-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/auswertung-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/gdpr-pdf-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/geraete-zustaende-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/kernpfad.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/konto-loeschen-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/lager-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/mahnwesen-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/material-rechnung-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-asset-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-assign-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-batch-schedule-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-browse-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-kunden-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-photo-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-reload-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-reschedule-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-schedule-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-start-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/offline-wphoto-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/passwort-reset-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/photo-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/rechnung-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/rechnung-email-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/rechtstexte-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/reschedule-portal-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/responsive-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/rollen-routen-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/run-all-e2e.sh` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/run-e2e.sh` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/sammel-mahnung-e2e.mjs` | ☐ | — | — | ▶ | ☐ |
| `frontend/e2e/vertrag-e2e.mjs` | ☐ | — | — | ▶ | ☐ |

### frontend/src (Wurzel/auth/styles)  (5)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `frontend/src/App.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/auth/AuthContext.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/index.css` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/main.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/styles/tokens.css` | ☐ | ☐ | ☐ | ✅ | ☐ |

### frontend/src/api  (38)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `frontend/src/api/__tests__/mockAssets.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/mockContracts.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/mockInvoices.payments.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/mockPlans.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/mockProtocols.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/mockStore.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/mockTasks.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/mockTechnicians.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/offlineReads.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/offlineStatus.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/__tests__/platform.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/http/__tests__/authTransport.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/http/__tests__/durchstich.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/http/__tests__/reschedule.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/http/client.ts` | ✅ | ☐ | ✅ | ✅ | ☐ |
| `frontend/src/api/http/httpApis.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/index.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockAssets.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockAudit.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockAuth.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockContracts.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockFeed.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockInvoices.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockJobs.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockMaterials.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockProtocols.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockQuotes.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockReports.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockReschedule.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockStore.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockTasks.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockTechnicians.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/mockUsers.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/offline.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/offlineReads.ts` | ✅ | ☐ | ✅ | ✅ | ☐ |
| `frontend/src/api/platform.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/api/refreshStore.ts` | ✅ | ☐ | ✅ | ✅ | ☐ |
| `frontend/src/api/types.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |

### frontend/src/components  (18)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `frontend/src/components/DiktierButton.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/ErrorBoundary.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/ListStates.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/MaterialPicker.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/ObjektKopf.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/RetentionNotice.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/SendDocumentDialog.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/SendReminderDialog.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/StatusBadge.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/UnterschriftCanvas.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/WartungsFotos.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/ZahlungenSektion.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/__tests__/ErrorBoundary.test.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/__tests__/ListStates.test.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/__tests__/ObjektKopf.test.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/__tests__/RetentionNotice.test.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/__tests__/SendReminderDialog.test.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/components/__tests__/ZahlungenFehler.test.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |

### frontend/src/lib  (34)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `frontend/src/lib/__tests__/ampel.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/calendarLinks.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/dispatch.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/documentEmail.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/dunning.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/idb.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/legalTemplates.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/money.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/offlineAssets.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/offlineProtocol.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/offlineTasks.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/plan.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/reminderLeadDays.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/speech.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/__tests__/statusBadge.test.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/ampel.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/calendarLinks.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/contracts.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/defectTransitions.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/dispatch.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/documentEmail.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/dunning.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/idb.ts` | ✅ | ☐ | ✅ | ✅ | ☐ |
| `frontend/src/lib/legalTemplates.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/money.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/offlineAssets.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/offlineProtocol.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/offlineTasks.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/plan.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/protokoll.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/reminderLeadDays.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/speech.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/statusBadge.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/lib/useModalA11y.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |

### frontend/src/pages  (27)

| Datei | P1 | P2 | P3 | P4 | P5 |
|---|:--:|:--:|:--:|:--:|:--:|
| `frontend/src/pages/AngebotDetail.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Angebote.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Anmelden.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Aufgaben.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Auswertungen.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Dashboard.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Einsatzplan.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Einstellungen.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Heute.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Kunden.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/KundenDetail.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Lager.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/LagerDetail.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Nachrichten.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/OffenePosten.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Plan.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Protokoll.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/RechnungDetail.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Rechnungen.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Techniker.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/TerminVerschieben.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Verkaufschancen.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/Vertraege.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/VertragDetail.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/__tests__/EindeutigeKnopfnamen.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/__tests__/GleicherQueryKey.test.ts` | ☐ | ☐ | ☐ | ✅ | ☐ |
| `frontend/src/pages/__tests__/HeuteOfflineStart.test.tsx` | ☐ | ☐ | ☐ | ✅ | ☐ |

**Summe Dateien:** 646 · davon in P1 (Logik) v2-tief erfasst: 322
