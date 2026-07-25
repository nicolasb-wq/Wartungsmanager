using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Crm;
using Wm.Domain.Sales;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>D2 (ADR-0063) — Rechnungen: aus angenommenem Angebot (Positionen/MwSt übernommen)
/// ODER frei, Statusfluss (Nummer/Fälligkeit bei „gestellt", Zahldatum bei „bezahlt"),
/// Guards, office-only.</summary>
public sealed class InvoiceEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomer(Guid orgId, string name = "Familie Sanft")
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = name };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private async Task<Guid> SeedAcceptedQuote(Guid orgId, Guid customerId)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var q = new Quote
        {
            Id = Guid.NewGuid(), CustomerId = customerId, Number = 1, Status = QuoteStatus.Accepted,
            TaxRatePercent = 19, SmallBusiness = false, Title = "Reparatur",
            Lines = { new QuoteLine { Id = Guid.NewGuid(), Position = 1, Description = "Reinigung", Quantity = 2m, UnitPriceCents = 1000 } },
        };
        await TestData.InTx(ctx, async () => { ctx.Add(q); await ctx.SaveChangesAsync(); });
        return q.Id;
    }

    [Fact]
    public async Task Aus_angenommenem_Angebot_erzeugen_stellen_bezahlen()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var quoteId = await SeedAcceptedQuote(orgId, customerId);

        // Aus dem Angebot erzeugen ⇒ Entwurf, Positionen/MwSt übernommen, noch keine Nummer.
        var created = await client.PostAsJsonAsync("/api/v1/invoices", new { sourceQuoteId = quoteId });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var inv = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = inv.GetProperty("id").GetGuid();
        Assert.Equal("draft", inv.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, inv.GetProperty("number").ValueKind);
        Assert.Equal(1, inv.GetProperty("lines").GetArrayLength());
        Assert.Equal(2000, inv.GetProperty("subtotalCents").GetInt32());
        Assert.Equal(380, inv.GetProperty("taxCents").GetInt32());
        Assert.Equal(2380, inv.GetProperty("grossCents").GetInt32());

        // Entwurf → Bezahlt (Sprung) ⇒ 422.
        var jump = await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "paid" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, jump.StatusCode);

        // Stellen ⇒ Nummer 1, Rechnungsdatum + Fälligkeit gesetzt.
        var issued = await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        var iss = await issued.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("issued", iss.GetProperty("status").GetString());
        Assert.Equal(1, iss.GetProperty("number").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, iss.GetProperty("issuedOn").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, iss.GetProperty("dueOn").ValueKind);

        // Gestellt ist nicht mehr editierbar ⇒ 409.
        var edit = await client.PutAsJsonAsync($"/api/v1/invoices/{id}", new { lines = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);

        // Bezahlt ⇒ Zahldatum gesetzt.
        var paid = await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "paid" });
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.NotEqual(JsonValueKind.Null,
            (await paid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paidOn").ValueKind);
    }

    [Fact]
    public async Task Nicht_angenommenes_Angebot_wird_abgewiesen_422()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        // Entwurfs-Angebot (nicht angenommen).
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var q = new Quote { Id = Guid.NewGuid(), CustomerId = customerId, Number = 5, Status = QuoteStatus.Draft, TaxRatePercent = 19 };
        await TestData.InTx(ctx, async () => { ctx.Add(q); await ctx.SaveChangesAsync(); });

        var r = await client.PostAsJsonAsync("/api/v1/invoices", new { sourceQuoteId = q.Id });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task Angebot_nur_einmal_abrechnen_422()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var quoteId = await SeedAcceptedQuote(orgId, customerId);

        var first = await client.PostAsJsonAsync("/api/v1/invoices", new { sourceQuoteId = quoteId });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var second = await client.PostAsJsonAsync("/api/v1/invoices", new { sourceQuoteId = quoteId });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
    }

    [Fact]
    public async Task Freie_Rechnung_ohne_Positionen_kann_nicht_gestellt_werden_422()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);

        var created = await client.PostAsJsonAsync("/api/v1/invoices", new { customerId });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Ohne Positionen stellen ⇒ 422.
        var issueEmpty = await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, issueEmpty.StatusCode);

        // Position setzen, dann stellen ⇒ ok.
        await client.PutAsJsonAsync($"/api/v1/invoices/{id}", new
        {
            lines = new[] { new { description = "Arbeitsstunde", quantity = 3, unitPriceCents = 5000 } },
        });
        var issued = await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
    }

    [Fact]
    public async Task Fremde_Org_sieht_die_Rechnung_nicht()
    {
        var (clientA, orgA) = await RegisterAsync();
        var custA = await SeedCustomer(orgA);
        await clientA.PostAsJsonAsync("/api/v1/invoices", new { customerId = custA });

        var (clientB, _) = await RegisterAsync();
        var listB = await clientB.GetFromJsonAsync<JsonElement>("/api/v1/invoices?page=1&pageSize=20");
        Assert.Equal(0, listB.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Invoices_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/invoices")).StatusCode);
    }
}
