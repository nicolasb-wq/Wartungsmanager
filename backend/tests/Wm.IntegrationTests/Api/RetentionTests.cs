using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ADR-0035 (Datenaufbewahrung): GET /customers/retention-candidates listet
/// soft-gelöschte Kunden, deren Löschung länger als die Frist (Default 10 J.)
/// zurückliegt und die noch PII tragen — org-gescopet, admin-only.
/// </summary>
public sealed class RetentionTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Customer> SeedCustomerAsync(Guid orgId, string name, string? email)
    {
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = name, Email = email };
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c;
    }

    private Task SetDeletedAtAsync(Guid id, DateTimeOffset when)
        => Fx.RawScalar("UPDATE customer SET deleted_at = @d WHERE id = @i", ("d", when), ("i", id));

    private async Task<HttpClient> ClientForRoleAsync(HttpClient admin, string role)
    {
        var email = $"{role}-{Guid.NewGuid():N}@test.de";
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = $"{role} Nutzer", role, password = "geheim-123456" })).StatusCode);
        var client = Factory.CreateClient();
        var token = (await (await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = "geheim-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Retention_listet_nur_lange_geloeschte_nicht_anonymisierte()
    {
        var (client, orgId) = await RegisterAsync();
        var now = DateTimeOffset.UtcNow;

        var laengstFaellig = await SeedCustomerAsync(orgId, "Lange gelöscht", "alt@example.de");
        var kuerzlich = await SeedCustomerAsync(orgId, "Kürzlich gelöscht", "neu@example.de");
        var aktiv = await SeedCustomerAsync(orgId, "Aktiv", "aktiv@example.de");
        var schonAnon = await SeedCustomerAsync(orgId, "Gelöschter Kunde", null);   // Sentinel

        await SetDeletedAtAsync(laengstFaellig.Id, now.AddYears(-11));   // > 10 J. ⇒ fällig
        await SetDeletedAtAsync(kuerzlich.Id, now.AddYears(-1));         // < 10 J. ⇒ nein
        await SetDeletedAtAsync(schonAnon.Id, now.AddYears(-11));        // alt, aber schon anonymisiert ⇒ nein
        // aktiv: kein deleted_at ⇒ nein

        var r = await client.GetFromJsonAsync<JsonElement>("/api/v1/customers/retention-candidates");
        Assert.Equal(10, r.GetProperty("retentionYears").GetInt32());
        var ids = r.GetProperty("customers").EnumerateArray()
            .Select(c => c.GetProperty("id").GetGuid()).ToList();

        Assert.Contains(laengstFaellig.Id, ids);
        Assert.DoesNotContain(kuerzlich.Id, ids);
        Assert.DoesNotContain(aktiv.Id, ids);
        Assert.DoesNotContain(schonAnon.Id, ids);
    }

    [Fact]
    public async Task Retention_ist_org_gescopet()
    {
        var (_, orgA) = await RegisterAsync();
        var fremd = await SeedCustomerAsync(orgA, "Fremd alt gelöscht", "x@example.de");
        await SetDeletedAtAsync(fremd.Id, DateTimeOffset.UtcNow.AddYears(-11));

        var clientB = await RegisterClientAsync();   // andere Org
        var r = await clientB.GetFromJsonAsync<JsonElement>("/api/v1/customers/retention-candidates");
        var ids = r.GetProperty("customers").EnumerateArray()
            .Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.DoesNotContain(fremd.Id, ids);
    }

    [Fact]
    public async Task Retention_braucht_Admin_Rolle()
    {
        var client = await RegisterClientAsync();
        var tech = await ClientForRoleAsync(client, "technician");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.GetAsync("/api/v1/customers/retention-candidates")).StatusCode);
    }
}
