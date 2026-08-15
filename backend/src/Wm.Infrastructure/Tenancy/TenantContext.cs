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

    /// <summary>Nur für Portal-Sitzungen (Rolle Kunde) gesetzt (aus dem JWT-Claim "cust").
    /// Bindet die restriktive Policy portal_customer_scope (Migration 061) an genau diesen
    /// Kunden: gesetzt ⇒ nur die eigenen Kunden-/Rechnungsdaten sichtbar; ungesetzt (Büro/Admin/
    /// Jobs) ⇒ die Policy erlaubt alles (nur tenant_isolation greift). null bei allen Nicht-Kunden.</summary>
    Guid? CustomerId { get; set; }
}

public sealed class TenantContext : ITenantContext
{
    public Guid? OrganizationId { get; set; }
    public Guid? CustomerId { get; set; }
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
    // EF Core 10: (connection, eventData, result) statt (transaction, eventData) —
    // die gestartete Transaktion kommt als result herein und wird durchgereicht.
    public override async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        // Fail-closed: ohne Kontext wird KEIN set_config ausgeführt →
        // RLS-Policies werfen bei current_setting(...) einen Fehler (Test T4).
        if (tenant.OrganizationId is { } orgId)
        {
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = result;
            // app.current_customer NUR für Portal-Sitzungen (Rolle Kunde) setzen — transaktionslokal,
            // wie current_org. Die restriktive Policy portal_customer_scope (061) greift ausschließlich,
            // wenn dieser GUC gesetzt ist; Büro/Admin/Jobs lassen ihn ungesetzt ⇒ Policy erlaubt alles.
            cmd.CommandText = "SELECT set_config('app.current_org', @org, true)"
                + (tenant.CustomerId is not null ? ", set_config('app.current_customer', @cust, true)" : "");
            var p = cmd.CreateParameter();
            p.ParameterName = "org";
            p.Value = orgId.ToString();
            cmd.Parameters.Add(p);
            if (tenant.CustomerId is { } custId)
            {
                var pc = cmd.CreateParameter();
                pc.ParameterName = "cust";
                pc.Value = custId.ToString();
                cmd.Parameters.Add(pc);
            }
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
        return await base.TransactionStartedAsync(connection, eventData, result, cancellationToken);
    }

    // Sync-Pfad ebenfalls abdecken: BeginTransaction() (ohne Async) würde sonst
    // am Interceptor vorbeilaufen — RLS bliebe fail-closed (kein Datenleck),
    // aber jeder synchrone Zugriff wäre funktional tot.
    public override DbTransaction TransactionStarted(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result)
    {
        if (tenant.OrganizationId is { } orgId)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = result;
            cmd.CommandText = "SELECT set_config('app.current_org', @org, true)"
                + (tenant.CustomerId is not null ? ", set_config('app.current_customer', @cust, true)" : "");
            var p = cmd.CreateParameter();
            p.ParameterName = "org";
            p.Value = orgId.ToString();
            cmd.Parameters.Add(p);
            if (tenant.CustomerId is { } custId)
            {
                var pc = cmd.CreateParameter();
                pc.ParameterName = "cust";
                pc.Value = custId.ToString();
                cmd.Parameters.Add(pc);
            }
            cmd.ExecuteNonQuery();
        }
        return base.TransactionStarted(connection, eventData, result);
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
