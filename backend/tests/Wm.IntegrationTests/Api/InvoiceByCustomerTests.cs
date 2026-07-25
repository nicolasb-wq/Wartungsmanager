using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>Kundenakte-Finanzsicht — <c>GET /invoices/by-customer/{id}</c> listet nur die Rechnungen
/// dieses Kunden (neueste zuerst) und rechnet den offenen Saldo (Forderung − Zahlungen).</summary>
public sealed class InvoiceByCustomerTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomer(Guid orgId, string name)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = name };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private static async Task<Guid> IssueInvoice(HttpClient client, Guid customerId, int priceCents = 40000)
    {
        var id = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PutAsJsonAsync($"/api/v1/invoices/{id}", new
        {
            lines = new[] { new { description = "Arbeit", quantity = 1m, unitPriceCents = priceCents } },
        });
        await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        return id;
    }

    [Fact]
    public async Task Listet_nur_die_Rechnungen_des_Kunden_mit_offenem_Saldo()
    {
        var (client, orgId) = await RegisterAsync();
        var kundeA = await SeedCustomer(orgId, "Kunde A");
        var kundeB = await SeedCustomer(orgId, "Kunde B");

        var teilbezahlt = await IssueInvoice(client, kundeA);   // brutto 47.600
        await client.PostAsJsonAsync($"/api/v1/invoices/{teilbezahlt}/payments", new { amountCents = 20000 });
        var vollBezahlt = await IssueInvoice(client, kundeA);
        await client.PostAsJsonAsync($"/api/v1/invoices/{vollBezahlt}/payments", new { amountCents = 47600 });
        await IssueInvoice(client, kundeB);   // fremder Kunde ⇒ darf NICHT auftauchen

        var body = await (await client.GetAsync($"/api/v1/invoices/by-customer/{kundeA}"))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(2, body.GetProperty("items").GetArrayLength());
        // Offener Saldo = nur die Teilzahlung offen (47.600 − 20.000 = 27.600); die andere ist bezahlt.
        Assert.Equal(27600, body.GetProperty("openTotalCents").GetInt64());

        // Beide Belege gehören Kunde A; die voll bezahlte hat offen 0 und Status paid.
        var offenSummen = body.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("openCents").GetInt64()).OrderBy(x => x).ToArray();
        Assert.Equal([0, 27600], offenSummen);
    }

    [Fact]
    public async Task Kunde_ohne_Rechnungen_liefert_leere_Liste()
    {
        var (client, orgId) = await RegisterAsync();
        var kunde = await SeedCustomer(orgId, "Neu");

        var body = await (await client.GetAsync($"/api/v1/invoices/by-customer/{kunde}"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, body.GetProperty("items").GetArrayLength());
        Assert.Equal(0, body.GetProperty("openTotalCents").GetInt64());
    }
}
