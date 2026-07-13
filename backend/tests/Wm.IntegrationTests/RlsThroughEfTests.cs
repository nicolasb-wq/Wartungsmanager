using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests;

/// <summary>
/// B3-Pflichttest 3 — RLS über EF: Die psql-Suite (T1–T7) beweist die Policies
/// auf DB-Ebene; HIER geht es um den Weg durch den EF-Stack: Interceptor
/// (set_config transaktionslokal), Global Query Filter, SaveChanges-Interceptor.
/// </summary>
[Collection("pg")]
public sealed class RlsThroughEfTests(PostgresFixture fx)
{
    [Fact]
    public async Task Org_B_sieht_die_Kunden_von_Org_A_nicht()
    {
        var a = await TestData.SeedOrgGraph(fx);
        var b = await TestData.SeedOrgGraph(fx);

        // Org A sieht den eigenen Kunden
        await using (var ctxA = fx.CreateContext(new TenantContext { OrganizationId = a.OrgId }))
        {
            var visible = await TestData.InTx(ctxA, () => ctxA.Customers.ToListAsync());
            Assert.Single(visible);
            Assert.Equal(a.CustomerId, visible[0].Id);
        }

        // Org B: weder in der Liste noch per gezielter Id-Suche
        await using var ctxB = fx.CreateContext(new TenantContext { OrganizationId = b.OrgId });
        var listB = await TestData.InTx(ctxB, () => ctxB.Customers.ToListAsync());
        Assert.DoesNotContain(listB, c => c.Id == a.CustomerId);

        var byId = await TestData.InTx(ctxB,
            () => ctxB.Customers.SingleOrDefaultAsync(c => c.Id == a.CustomerId));
        Assert.Null(byId);
    }

    [Fact]
    public async Task RLS_haelt_auch_OHNE_EF_QueryFilter_stand()
    {
        // Defense in Depth: IgnoreQueryFilters schaltet den EF-Filter ab —
        // die DB-Policy MUSS trotzdem greifen. Das ist der Unterschied zwischen
        // "Komfort-Filter" und echter Sicherheit.
        var a = await TestData.SeedOrgGraph(fx);
        var b = await TestData.SeedOrgGraph(fx);

        await using var ctxB = fx.CreateContext(new TenantContext { OrganizationId = b.OrgId });
        var leaked = await TestData.InTx(ctxB, () => ctxB.Customers
            .IgnoreQueryFilters()
            .Where(c => c.Id == a.CustomerId)
            .ToListAsync());
        Assert.Empty(leaked);
    }

    [Fact]
    public async Task Ohne_Tenant_Kontext_wirft_EF_fail_closed()
    {
        await TestData.SeedOrgGraph(fx);

        // Kein OrganizationId gesetzt → der Query-Filter evaluiert
        // RequiredOrganizationId → InvalidOperationException VOR jedem SQL.
        await using var ctx = fx.CreateContext(new TenantContext());
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => TestData.InTx(ctx, () => ctx.Customers.ToListAsync()));
        Assert.Contains("fail-closed", ex.Message);
    }

    [Fact]
    public async Task Ohne_set_config_blockt_die_DB_selbst_fail_closed()
    {
        // Selbst wer den EF-Filter umgeht UND den Interceptor aushebelt
        // (kein Tenant-Kontext ⇒ kein set_config), kommt an der Policy nicht
        // vorbei: current_setting('app.current_org') schlägt fehl.
        await TestData.SeedOrgGraph(fx);

        await using var ctx = fx.CreateContext(new TenantContext());
        var ex = await Assert.ThrowsAnyAsync<Exception>(
            () => TestData.InTx(ctx, () => ctx.Customers.IgnoreQueryFilters().ToListAsync()));
        Assert.IsAssignableFrom<PostgresException>(ex);
    }

    [Fact]
    public async Task SaveChanges_setzt_OrganizationId_automatisch()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };

        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Auto-Org-Kunde" };
        Assert.Equal(Guid.Empty, customer.OrganizationId);   // Vorbedingung

        await using var ctx = fx.CreateContext(tenant);
        await TestData.InTx(ctx, async () => { ctx.Add(customer); await ctx.SaveChangesAsync(); });

        Assert.Equal(g.OrgId, customer.OrganizationId);   // Interceptor hat gesetzt
        var raw = await fx.RawScalar(
            "SELECT organization_id FROM customer WHERE id = @id", ("id", customer.Id));
        Assert.Equal(g.OrgId, raw);
    }

    [Fact]
    public async Task Einschleusen_fremder_OrganizationId_scheitert_am_WITH_CHECK()
    {
        // Angriffsszenario: Tenant B versucht, einen Datensatz mit der Org-Id
        // von A zu schreiben. Der SaveChanges-Interceptor überschreibt nur
        // Guid.Empty — der vorbesetzte Wert bleibt und muss an der
        // WITH-CHECK-Klausel der Policy zerschellen (SQLSTATE 42501).
        var a = await TestData.SeedOrgGraph(fx);
        var b = await TestData.SeedOrgGraph(fx);

        var smuggled = new Customer
        {
            Id = Guid.NewGuid(),
            OrganizationId = a.OrgId,   // fremde Org!
            DisplayName = "Eingeschleuster Kunde",
        };
        await using var ctxB = fx.CreateContext(new TenantContext { OrganizationId = b.OrgId });
        var ex = await Assert.ThrowsAsync<DbUpdateException>(
            () => TestData.InTx(ctxB, async () => { ctxB.Add(smuggled); await ctxB.SaveChangesAsync(); }));
        var pg = Assert.IsAssignableFrom<PostgresException>(ex.InnerException);
        Assert.Equal("42501", pg.SqlState);   // insufficient_privilege = RLS WITH CHECK

        var raw = await fx.RawScalar("SELECT count(*) FROM customer WHERE id = @id", ("id", smuggled.Id));
        Assert.Equal(0L, raw);   // nichts geschrieben
    }

    [Fact]
    public async Task Update_ueber_Org_Grenze_aendert_nichts()
    {
        // B lädt A's Kunden nicht — aber was, wenn Code ein detachtes Entity
        // mit fremder Id einfach attached und speichert? RLS filtert das UPDATE
        // auf 0 Zeilen → EF meldet DbUpdateConcurrencyException, Daten unversehrt.
        var a = await TestData.SeedOrgGraph(fx);
        var b = await TestData.SeedOrgGraph(fx);

        var forged = new Customer
        {
            Id = a.CustomerId,
            OrganizationId = a.OrgId,
            DisplayName = "MANIPULIERT",
        };
        await using var ctxB = fx.CreateContext(new TenantContext { OrganizationId = b.OrgId });
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => TestData.InTx(ctxB, async ()
                => { ctxB.Update(forged); await ctxB.SaveChangesAsync(); }));

        var raw = await fx.RawScalar(
            "SELECT display_name FROM customer WHERE id = @id", ("id", a.CustomerId));
        Assert.Equal("Testkunde GmbH", raw);   // Original unangetastet
    }
}
