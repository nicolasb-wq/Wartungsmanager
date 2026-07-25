using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>Buchhaltungs-Export der Rechnungen als CSV — echte Belege (nicht Entwürfe), mit
/// Zahlungen/Offen-Betrag, optional je Jahr, deutsches Excel-Format; office-gated.</summary>
public sealed class InvoiceExportEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomer(Guid orgId, string name)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = name };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private static async Task<Guid> IssueInvoice(HttpClient client, Guid customerId)
    {
        var id = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PutAsJsonAsync($"/api/v1/invoices/{id}", new
        {
            lines = new[] { new { description = "Arbeit", quantity = 1m, unitPriceCents = 40000 } },
        });
        await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        return id;   // brutto 47.600
    }

    [Fact]
    public async Task Export_liefert_CSV_mit_echten_Belegen_und_Betraegen()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId, "Familie Zahler");
        var inv = await IssueInvoice(client, customerId);
        await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/payments", new { amountCents = 20000 });
        // Ein Entwurf darf NICHT im Export erscheinen.
        await client.PostAsJsonAsync("/api/v1/invoices", new { customerId });

        var resp = await client.GetAsync("/api/v1/invoices/export.csv");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("text/csv; charset=utf-8", resp.Content.Headers.ContentType?.ToString());
        Assert.Contains("rechnungen.csv", resp.Content.Headers.ContentDisposition?.FileName);

        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "UTF-8-BOM fehlt");
        var csv = System.Text.Encoding.UTF8.GetString(bytes);

        Assert.Contains("Rechnungsnr.", csv);
        Assert.Contains("Familie Zahler", csv);
        Assert.Contains("476,00", csv);        // Brutto
        Assert.Contains("200,00", csv);        // Bezahlt
        Assert.Contains("276,00", csv);        // Offen (476 − 200)
        Assert.Contains("Gestellt", csv);
        // Genau eine Datenzeile (Header + 1 Beleg); der Entwurf fehlt.
        var dataLines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, dataLines.Length);
    }

    [Fact]
    public async Task Jahresfilter_grenzt_auf_das_Rechnungsjahr_ein()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId, "Kunde");
        await IssueInvoice(client, customerId);   // Rechnungsdatum = heute
        var thisYear = DateTime.UtcNow.Year;

        var thisYearCsv = await (await client.GetAsync($"/api/v1/invoices/export.csv?year={thisYear}")).Content.ReadAsStringAsync();
        Assert.Contains("476,00", thisYearCsv);

        var lastYearCsv = await (await client.GetAsync($"/api/v1/invoices/export.csv?year={thisYear - 1}")).Content.ReadAsStringAsync();
        var lines = lastYearCsv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(lines);   // nur der Header, keine Belege im Vorjahr
    }
}
