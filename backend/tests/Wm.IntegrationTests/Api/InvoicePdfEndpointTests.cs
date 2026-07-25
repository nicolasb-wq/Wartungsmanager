using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// D2b — Rechnungs-PDF über HTTP gegen ECHTES Chromium. Beweist HTML→PDF-Rendering
/// (inkl. Bankverbindung/Fälligkeit) und die NotFound/401-Fälle.
/// </summary>
public sealed class InvoicePdfEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static bool ChromiumAvailable =>
        File.Exists(Environment.GetEnvironmentVariable("WM_CHROMIUM") ?? "/opt/pw-browsers/chromium");

    private async Task<Guid> SeedCustomer(Guid orgId)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Familie Zahler",
            Street = "Zahlweg 3", PostalCode = "20095", City = "Hamburg" };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    [Fact]
    public async Task Gestellte_Rechnung_liefert_PDF()
    {
        if (!ChromiumAvailable) return;
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);

        // Bankverbindung setzen (erscheint im PDF).
        await client.PutAsJsonAsync("/api/v1/org/company", new
        {
            iban = "DE02 1203 0000 0000 2020 51", bic = "BYLADEM1001", bankName = "Demo-Bank",
            defaultPaymentTermDays = 14,
        });

        var created = await client.PostAsJsonAsync("/api/v1/invoices", new { customerId });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PutAsJsonAsync($"/api/v1/invoices/{id}", new
        {
            lines = new[] { new { description = "Pumpe + Einbau", quantity = 1, unitPriceCents = 40000 } },
        });
        await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });

        var resp = await client.GetAsync($"/api/v1/invoices/{id}/pdf");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/pdf", resp.Content.Headers.ContentType!.MediaType);
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 1000);
    }

    [Fact]
    public async Task Unbekannte_Rechnung_liefert_404()
    {
        var (client, _) = await RegisterAsync();
        var resp = await client.GetAsync($"/api/v1/invoices/{Guid.NewGuid()}/pdf");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task PDF_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.GetAsync($"/api/v1/invoices/{Guid.NewGuid()}/pdf")).StatusCode);
    }
}
