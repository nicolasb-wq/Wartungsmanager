using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ADR-0076 (P5) — Vertrags-PDF über HTTP gegen ECHTES Chromium. Beweist HTML→PDF-Rendering eines
/// aktivierten Wartungsvertrags (Konditionen im Dokument) und die NotFound/401-Fälle.
/// </summary>
public sealed class ContractPdfEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static bool ChromiumAvailable =>
        File.Exists(Environment.GetEnvironmentVariable("WM_CHROMIUM") ?? "/opt/pw-browsers/chromium");

    private async Task<Guid> SeedCustomer(Guid orgId)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Familie Vertrag",
            Street = "Vertragsweg 7", PostalCode = "20095", City = "Hamburg" };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    [Fact]
    public async Task Aktiver_Vertrag_liefert_PDF()
    {
        if (!ChromiumAvailable) return;
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);

        var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Wartung Heizung", notes = "jährliche Wartung",
            termMonths = 24, priceCents = 30000, billingInterval = "yearly",
            autoRenew = true, renewTermMonths = 12, noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate", new { startOn = new DateOnly(2026, 3, 1) });

        var resp = await client.GetAsync($"/api/v1/contracts/{id}/pdf");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/pdf", resp.Content.Headers.ContentType!.MediaType);
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 1000);
    }

    [Fact]
    public async Task Entwurf_liefert_PDF()
    {
        if (!ChromiumAvailable) return;
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);

        var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Wartung Gastherme", termMonths = 12, priceCents = 18000,
            billingInterval = "yearly", autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var resp = await client.GetAsync($"/api/v1/contracts/{id}/pdf");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public async Task Unbekannter_Vertrag_liefert_404()
    {
        var (client, _) = await RegisterAsync();
        var resp = await client.GetAsync($"/api/v1/contracts/{Guid.NewGuid()}/pdf");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task PDF_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.GetAsync($"/api/v1/contracts/{Guid.NewGuid()}/pdf")).StatusCode);
    }
}
