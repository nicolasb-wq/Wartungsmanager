using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wm.Domain.Documents.Application;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance.Application;
using Wm.Domain.Messaging.Application;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Auth;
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
        services.AddScoped<ReminderPlanningService>();

        // B6: CRUD-Repositories (reiner Datenzugriff, direkt von Endpoints genutzt).
        services.AddScoped<Repositories.CustomerRepository>();
        services.AddScoped<Repositories.AssetsRepository>();
        services.AddScoped<Repositories.PlanRepository>();
        services.AddScoped<Repositories.TaskQueryRepository>();
        services.AddScoped<Repositories.ProtocolRepository>();
        services.AddScoped<Repositories.DefectQueryRepository>();
        services.AddScoped<Repositories.MeRepository>();
        services.AddScoped<Repositories.CustomerImportRepository>();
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
        return services;
    }
}
