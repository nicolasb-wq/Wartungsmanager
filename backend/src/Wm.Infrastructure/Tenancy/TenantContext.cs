using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;   // Review-Befund 3: fehlte

namespace Wm.Infrastructure.Tenancy;

/// <summary>
/// Hält die Org des aktuellen Requests (Scoped) bzw. des aktuellen Job-Scopes.
/// Wird von der Auth-Middleware (AP 2.1) aus dem org_id-Claim befüllt,
/// in Hintergrund-Jobs explizit via <see cref="TenantScopeRunner"/>.
/// </summary>
public interface ITenantContext
{
    Guid? OrganizationId { get; set; }
    Guid RequiredOrganizationId => OrganizationId
        ?? throw new InvalidOperationException(
            "Kein Tenant-Kontext gesetzt — Zugriff auf Mandantendaten verweigert (fail-closed).");
}

public sealed class TenantContext : ITenantContext
{
    public Guid? OrganizationId { get; set; }
}

/// <summary>
/// AP 1.2 Schritt 3 — DAS zentrale RLS-Bindeglied:
/// Setzt bei jedem Transaktionsbeginn die PostgreSQL-Session-Variable
/// <c>app.current_org</c> TRANSAKTIONSLOKAL (set_config(..., true)).
/// Transaktionslokal ist Pflicht wegen Connection-Pooling — sonst "klebt"
/// der Kontext an wiederverwendeten Verbindungen (klassische RLS-Falle,
/// abgesichert durch Test T5 in db/tests/rls_isolation_test.sql).
///
/// Voraussetzung im DbContext: UseNpgsql(...) + Transaktion um jede Unit of Work.
/// Für Lesezugriffe ohne explizite Transaktion nutzt WmDbContext ebenfalls
/// Transaktionen (siehe dortigen Kommentar) — kein Weg an diesem Interceptor vorbei.
/// </summary>
public sealed class TenantTransactionInterceptor(ITenantContext tenant) : DbTransactionInterceptor
{
    public override async Task TransactionStartedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        // Fail-closed: ohne Kontext wird KEIN set_config ausgeführt →
        // RLS-Policies werfen bei current_setting(...) einen Fehler (Test T4).
        if (tenant.OrganizationId is { } orgId)
        {
            await using var cmd = transaction.Connection!.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = "SELECT set_config('app.current_org', @org, true)";
            var p = cmd.CreateParameter();
            p.ParameterName = "org";
            p.Value = orgId.ToString();
            cmd.Parameters.Add(p);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        await base.TransactionStartedAsync(transaction, eventData, cancellationToken);
    }
}

/// <summary>
/// AP 4.3: expliziter Tenant-Scope für Hintergrund-Jobs (Hangfire läuft außerhalb
/// von HTTP-Requests — RLS greift nur mit gesetztem Kontext!).
/// Verwendung: await runner.RunAsTenant(orgId, async sp => { ... });
/// </summary>
public sealed class TenantScopeRunner(IServiceScopeFactory scopeFactory)
{
    public async Task RunAsTenant(Guid organizationId, Func<IServiceProvider, Task> action)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().OrganizationId = organizationId;
        await action(scope.ServiceProvider);
    }
}
