using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wm.Domain.Documents.Application;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance.Application;
using Wm.Domain.Messaging.Application;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Auth;
using Wm.Infrastructure.Mail;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure;

/// <summary>
/// B4: Komposition der Infrastruktur — ein Aufruf verdrahtet DbContext,
/// Tenant-Interceptors, Uhr und alle Port-Adapter. Application-Services
/// (MaintenancePlanService & Co.) werden hier MIT registriert, damit Wm.Api
/// nur Ports konsumiert und nie selbst EF anfasst (Ports &amp; Adapters).
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddWmInfrastructure(
        this IServiceCollection services, string connectionString)
    {
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<TenantScopeRunner>();
        services.AddSingleton<IClock, SystemClock>();

        services.AddDbContext<WmDbContext>((sp, options) =>
        {
            var tenant = sp.GetRequiredService<ITenantContext>();
            options.UseNpgsql(connectionString);
            options.AddInterceptors(
                new TenantTransactionInterceptor(tenant),
                new TenantSaveChangesInterceptor(tenant));
        });

        // Port-Adapter (je Port genau EIN Adapter — B4)
        services.AddScoped<IMaintenancePlanRepository, MaintenancePlanEfRepository>();
        services.AddScoped<IMaintenanceTaskRepository, MaintenanceTaskEfRepository>();
        services.AddScoped<IBulkSchedulingPort, BulkSchedulingEfAdapter>();
        services.AddScoped<IReminderDataPort, ReminderDataEfAdapter>();
        services.AddScoped<ISendDataPort, SendDataEfAdapter>();
        services.AddScoped<IWeeklyDigestDataPort, WeeklyDigestDataEfAdapter>();
        services.AddScoped<IProtocolPort, ProtocolEfAdapter>();
        services.AddScoped<IDefectPort, DefectEfAdapter>();
        services.AddScoped<IIcsFeedPort, IcsFeedEfAdapter>();
        services.AddScoped<ICustomerReschedulePort, CustomerRescheduleEfAdapter>();   // ADR-0049

        // Application-Services (framework-frei, nur Ports). NUR was heute
        // vollständig auflösbar ist — ReminderSendService und WeeklyDigestService
        // brauchen IEmailSender/IInternalMailSender (B8) und kommen dort dazu
        // (ValidateOnBuild im Dev-Host würde sonst beim Start scheitern).
        // IcsFeedService braucht das Feed-Secret aus der Konfiguration (B6).
        services.AddScoped<MaintenancePlanService>();
        services.AddScoped<TaskStatusService>();
        services.AddScoped<BulkSchedulingService>();
        services.AddScoped<DefectService>();
        services.AddScoped<ProtocolCompletionService>();
        services.AddScoped<ProtocolVerificationService>();
        services.AddScoped<ReminderPlanningService>();

        // B6: CRUD-Repositories (reiner Datenzugriff, direkt von Endpoints genutzt).
        services.AddScoped<Repositories.QuoteRepository>();   // D1 (ADR-0060)
        services.AddScoped<Repositories.InvoiceRepository>();   // D2 (ADR-0063)
        services.AddScoped<Repositories.ServiceContractRepository>();   // ADR-0076: Wartungsverträge
        services.AddScoped<Billing.ContractBillingService>();   // ADR-0076 P3: automatische Vertrags-Rechnung
        // ContractReminderService (P9) braucht IInternalMailSender ⇒ in AddWmMail registriert.
        services.AddScoped<Repositories.ReportsRepository>();   // D4 (ADR-0065): Auswertungen
        services.AddScoped<Repositories.MaterialRepository>();   // D3 (ADR-0066): Lager
        services.AddScoped<Repositories.CustomerRepository>();
        services.AddScoped<Repositories.PortalRepository>();   // Etappe B: Kundenportal
        services.AddScoped<Repositories.AssetsRepository>();
        services.AddScoped<Repositories.PlanRepository>();
        services.AddScoped<Repositories.TaskQueryRepository>();
        services.AddScoped<Repositories.PersonMappingRepository>();   // CC-1 (Migration 067)
        services.AddScoped<Repositories.TechnicianOverviewRepository>();   // ADR-0051 (④a)
        services.AddScoped<Repositories.TechnicianMessageRepository>();    // ADR-0052 (④b)
        services.AddScoped<Repositories.ProtocolRepository>();
        services.AddScoped<Repositories.DefectQueryRepository>();
        services.AddScoped<Repositories.MeRepository>();
        services.AddScoped<Repositories.CustomerImportRepository>();
        services.AddScoped<Audit.AuditLogger>();   // Aktivitätsprotokoll (append-only, Migration 018)
        // DefectService ist bereits oben registriert.

        // B6 §5: bulk-assign (neuer schlanker Service + Adapter). TaskStatusService
        // und BulkSchedulingService sind bereits oben registriert.
        services.AddScoped<IBulkAssignPort, Adapters.BulkAssignEfAdapter>();
        services.AddScoped<BulkAssignService>();

        return services;
    }

    /// <summary>
    /// B5: Auth-Baustein. Getrennt von AddWmInfrastructure, weil die AuthOptions
    /// aus der Host-Konfiguration kommen (JwtSecret via ENV in Prod) und der
    /// Host sie VOR dem Aufruf validiert (Fail-fast bei schwachem Secret).
    /// </summary>
    public static IServiceCollection AddWmAuth(this IServiceCollection services, AuthOptions options)
    {
        if (options.JwtSecret.Length < 32)
            throw new InvalidOperationException(
                "Auth:JwtSecret muss mindestens 32 Zeichen haben (HS256) — in Prod per ENV setzen.");

        services.AddSingleton(options);
        services.AddSingleton<TokenService>();
        services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
        services.AddScoped<AuthService>();
        services.AddScoped<UserService>();          // AP 2.x: Benutzerverwaltung (admin-only)
        services.AddScoped<OrgSettingsService>();   // D4: Versand-/Testmodus-Einstellungen (admin-only)
        services.AddScoped<OrgDeletionService>();   // Z-25: Konto-/Betriebslöschung (admin-only, 30 Tage Frist)
        services.AddScoped<CompanyProfileService>();   // D1c: Absenderangaben (admin-only)
        services.AddScoped<LegalTextsService>();        // A3: Rechtstexte (admin-only)
        return services;
    }

    /// <summary>
    /// B8 — Mail-Baustein. Ohne konfigurierten SMTP-Host wird ins Log geschrieben
    /// statt gesendet (Dev/Test-Sicherheit). Registriert auch die zwei Services,
    /// die auf die Sender warten (ReminderSend + WeeklyDigest, in B4 zurückgestellt).
    /// </summary>
    /// <param name="rescheduleSecret">HMAC-Geheimnis für den login-losen Verschiebe-Link
    /// in Erinnerungs-Mails (ADR-0049 ②b) — dasselbe wie Feed/Portal. Leer ⇒ kein Link.</param>
    /// <param name="publicBaseUrl">Öffentliche Basis-URL der App (App:PublicBaseUrl), aus der
    /// der Link „{base}/termin/{token}" gebaut wird. Leer ⇒ kein Link (z. B. Tests).</param>
    public static IServiceCollection AddWmMail(this IServiceCollection services, MailOptions options,
        byte[]? rescheduleSecret = null, string? publicBaseUrl = null)
    {
        services.AddSingleton(options);
        if (string.IsNullOrEmpty(options.Host))
            services.AddScoped<IMailTransport, LoggingMailTransport>();
        else
            services.AddScoped<IMailTransport, SmtpMailTransport>();

        services.AddScoped<IEmailSender>(sp => new EmailSender(
            sp.GetRequiredService<IMailTransport>(),
            rescheduleSecret ?? [], publicBaseUrl ?? ""));
        services.AddScoped<IInternalMailSender, InternalMailSender>();
        services.AddScoped<DocumentMailService>();   // A2 — Beleg als PDF per Mail (nutzt PDF-Services)
        services.AddScoped<InvoiceReminderService>();   // Mahnwesen (ADR-0070) — Mahnung senden + Stufe fortführen
        services.AddScoped<ReminderSendService>();
        services.AddScoped<WeeklyDigestService>();
        services.AddScoped<Billing.ContractReminderService>();   // ADR-0076 P9: Ablauf-/Kündigungs-Erinnerung
        return services;
    }

    /// <summary>
    /// B7 — Job-Orchestratoren. Der OrgEnumerator nutzt die MIGRATOR-Verbindung
    /// (org_job_read-Policy, Migration 013); die Job-Arbeit läuft je Org als
    /// wm_app im Tenant-Scope. Hangfire selbst wird im Host verdrahtet (gated).
    /// </summary>
    public static IServiceCollection AddWmJobs(this IServiceCollection services, string migratorConnectionString)
    {
        services.AddSingleton(new Jobs.OrgEnumerator(migratorConnectionString));
        services.AddScoped<Jobs.MaintenanceJobs>();
        return services;
    }

    /// <summary>C2 — PDF-Rendering (Playwright/Chromium via Node) + Ablage/Service.</summary>
    public static IServiceCollection AddWmPdf(this IServiceCollection services, Pdf.PdfRenderOptions options)
    {
        services.AddSingleton(options);
        services.AddSingleton<Pdf.IProtocolPdfRenderer, Pdf.NodePlaywrightPdfRenderer>();
        services.AddScoped<Pdf.ProtocolPdfService>();
        services.AddScoped<Pdf.QuotePdfService>();   // D1b — Angebots-PDF
        services.AddScoped<Pdf.InvoicePdfService>();   // D2b — Rechnungs-PDF
        services.AddScoped<Pdf.ContractPdfService>();   // ADR-0076 P5 — Vertrags-PDF
        return services;
    }
}
