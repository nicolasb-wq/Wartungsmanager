using Microsoft.EntityFrameworkCore;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests;

/// <summary>Minimaler, gültiger Entity-Graph für Tests, die FK-Ketten brauchen.</summary>
internal sealed record OrgGraph(
    Guid OrgId, Guid CustomerId, Guid PropertyId, Guid AssetId, Guid PlanId);

internal static class TestData
{
    /// <summary>
    /// Legt Org → Kunde → Objekt → Anlage → Wartungsplan über EF an — als wm_app,
    /// mit RLS und beiden Interceptors. Schlägt der Seed fehl, ist das selbst
    /// schon ein Mapping-/RLS-Befund.
    /// </summary>
    public static async Task<OrgGraph> SeedOrgGraph(PostgresFixture fx)
    {
        var orgId = Guid.NewGuid();
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = fx.CreateContext(tenant);

        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Testkunde GmbH" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Hauptgebäude" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme Keller" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };

        await InTx(ctx, async () =>
        {
            // Organization ist bewusst KEIN ITenantEntity — Id explizit setzen,
            // RLS-Policy org_insert verlangt id == app.current_org.
            ctx.Add(new Organization { Id = orgId, Name = "Testbetrieb SHK" });
            ctx.AddRange(customer, property, asset, plan);
            await ctx.SaveChangesAsync();
        });

        return new OrgGraph(orgId, customer.Id, property.Id, asset.Id, plan.Id);
    }

    /// <summary>
    /// Explizite Transaktion um jede Unit of Work — DAS Betriebsmuster der App:
    /// erst die Transaktion feuert den TenantTransactionInterceptor (set_config),
    /// ohne sie schlägt jede RLS-Policy-Auswertung fehl (fail-closed).
    /// </summary>
    public static async Task InTx(WmDbContext ctx, Func<Task> action)
    {
        await using var tx = await ctx.Database.BeginTransactionAsync();
        await action();
        await tx.CommitAsync();
    }

    public static async Task<T> InTx<T>(WmDbContext ctx, Func<Task<T>> action)
    {
        await using var tx = await ctx.Database.BeginTransactionAsync();
        var result = await action();
        await tx.CommitAsync();
        return result;
    }
}
