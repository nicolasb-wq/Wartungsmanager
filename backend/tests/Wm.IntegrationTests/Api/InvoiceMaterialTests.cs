using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>D3b (ADR-0067) — Material auf Rechnung: eine Position aus einem Lagerartikel bucht
/// beim STELLEN der Rechnung einen Lager-Abgang (Entwurf/Bearbeiten nicht).</summary>
public sealed class InvoiceMaterialTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomer(Guid orgId)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Kunde" };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    [Fact]
    public async Task Material_auf_Rechnung_bucht_Abgang_beim_Stellen()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);

        // Artikel mit Bestand 20 (Verkauf 2,50 €).
        var matId = (await (await client.PostAsJsonAsync("/api/v1/materials",
            new { name = "Dichtung", unit = "Stk", minStock = 0, purchasePriceCents = 100, salePriceCents = 250, active = true }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/materials/{matId}/movements", new { delta = 20, reason = "purchase", note = (string?)null });

        // Freie Rechnung, Material-Position (Menge 3) hinzufügen.
        var invId = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PutAsJsonAsync($"/api/v1/invoices/{invId}", new
        {
            lines = new[] { new { description = "Dichtung", quantity = 3, unitPriceCents = 250, sourceMaterialId = matId } },
        });

        // Entwurf: Bestand noch unverändert (20).
        var before = await client.GetFromJsonAsync<JsonElement>($"/api/v1/materials/{matId}");
        Assert.Equal(20m, before.GetProperty("stock").GetDecimal());

        // Stellen ⇒ Abgang 3 gebucht, Bestand 17, Bewegung „Rechnung Nr. …".
        var issued = await client.PostAsJsonAsync($"/api/v1/invoices/{invId}/status", new { status = "issued" });
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);

        var after = await client.GetFromJsonAsync<JsonElement>($"/api/v1/materials/{matId}");
        Assert.Equal(17m, after.GetProperty("stock").GetDecimal());
        var movements = after.GetProperty("movements").EnumerateArray().ToList();
        Assert.Contains(movements, mv => mv.GetProperty("delta").GetDecimal() == -3m
            && mv.GetProperty("reason").GetString() == "consumption"
            && (mv.GetProperty("note").GetString() ?? "").StartsWith("Rechnung"));
    }
}
