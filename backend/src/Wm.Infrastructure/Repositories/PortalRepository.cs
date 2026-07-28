using Microsoft.EntityFrameworkCore;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Repositories;

/// <summary>Eigener Kontakt eines Kunden-Logins (Portal, Etappe B).</summary>
public sealed record PortalCustomer(
    Guid Id, string DisplayName, string? Email, string? Phone,
    string? Street, string? PostalCode, string? City, string OrgName);

/// <summary>
/// Etappe B — Kundenportal. Zentrale, geprüfte Stelle für die Kunden-Leseabfragen: JEDE
/// Methode nimmt die <c>customerId</c> aus dem JWT und begrenzt hart darauf (zusätzlich zur
/// Org-RLS im <see cref="Tx.InTxAsync"/>). Kein Aufrufer setzt die Id aus Request-Daten.
/// </summary>
public sealed class PortalRepository(WmDbContext ctx, ITenantContext tenant)
{
    public Task<PortalCustomer?> MeAsync(Guid customerId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.Customers.AsNoTracking()
                .Where(x => x.Id == customerId)
                .Select(x => new { x.Id, x.DisplayName, x.Email, x.Phone, x.Street, x.PostalCode, x.City })
                .SingleOrDefaultAsync(ct);
            if (c is null) return null;

            var orgName = await ctx.Organizations.AsNoTracking()
                .Where(o => o.Id == tenant.RequiredOrganizationId)
                .Select(o => o.Name).SingleAsync(ct);

            return new PortalCustomer(c.Id, c.DisplayName, c.Email, c.Phone, c.Street, c.PostalCode, c.City, orgName);
        });
}
