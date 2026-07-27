using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>Zahlungen (ADR-0071) — Zahlungseingänge (Teil/voll) zu einer Rechnung. Teilzahlung senkt
/// den offenen Betrag (Status bleibt „gestellt"), volle Deckung setzt automatisch „bezahlt"; Löschen
/// einer Zahlung macht das rückgängig. Entwurf ⇒ 409, Betrag ≤ 0 ⇒ 422.</summary>
public sealed class PaymentEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomer(Guid orgId)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Kunde" };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private static async Task<Guid> IssueInvoice(HttpClient client, Guid customerId)
    {
        var id = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PutAsJsonAsync($"/api/v1/invoices/{id}", new
        {
            title = "Pos", lines = new[] { new { description = "Arbeit", quantity = 1m, unitPriceCents = 40000 } },
        });
        await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        return id;   // brutto 47.600
    }

    [Fact]
    public async Task Teilzahlung_senkt_offen_Vollzahlung_setzt_bezahlt_Loeschen_macht_rueckgaengig()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var inv = await IssueInvoice(client, customerId);

        // Teilzahlung 200 € ⇒ offen 276, Status bleibt gestellt.
        var afterPartial = await (await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/payments",
            new { amountCents = 20000, note = "Anzahlung" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("issued", afterPartial.GetProperty("status").GetString());
        Assert.Equal(20000, afterPartial.GetProperty("paidCents").GetInt64());
        Assert.Equal(27600, afterPartial.GetProperty("openCents").GetInt64());

        // Offene Posten: erscheint mit reduziertem offenem Betrag.
        var open = await (await client.GetAsync("/api/v1/invoices/open")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(27600, open.GetProperty("items")[0].GetProperty("openCents").GetInt64());

        // Restzahlung ⇒ voll bezahlt.
        var afterFull = await (await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/payments",
            new { amountCents = 27600 })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("paid", afterFull.GetProperty("status").GetString());
        Assert.Equal(0, afterFull.GetProperty("openCents").GetInt64());
        Assert.NotNull(afterFull.GetProperty("paidOn").GetString());

        // Nicht mehr in den Offenen Posten.
        var open2 = await (await client.GetAsync("/api/v1/invoices/open")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, open2.GetProperty("count").GetInt32());

        // Die Restzahlung wieder löschen ⇒ zurück auf gestellt, offen 276.
        var payId = afterFull.GetProperty("payments").EnumerateArray()
            .First(p => p.GetProperty("amountCents").GetInt32() == 27600).GetProperty("id").GetGuid();
        var afterDelete = await (await client.DeleteAsync($"/api/v1/invoices/{inv}/payments/{payId}"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("issued", afterDelete.GetProperty("status").GetString());
        Assert.Equal(27600, afterDelete.GetProperty("openCents").GetInt64());
        Assert.Equal(JsonValueKind.Null, afterDelete.GetProperty("paidOn").ValueKind);
    }

    [Fact]
    public async Task Z3_1_Als_bezahlt_markierte_Rechnung_zeigt_in_der_Detailansicht_offen_0()
    {
        // Geschwister von Z2-7: „als bezahlt markieren" (Issued→Paid) legt KEINEN Zahlungsdatensatz an.
        // Die Detailansicht (GET /invoices/{id}) darf dann NICHT „offen = voll" zeigen — sonst böte die
        // Zahlungssektion trotz Status „Bezahlt" erneut die Erfassung an und das Audit bekäme den falschen Wert.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var inv = await IssueInvoice(client, customerId);   // brutto 47.600, kein Zahlungssatz

        var mark = await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/status", new { status = "paid" });
        Assert.True(mark.IsSuccessStatusCode, $"als bezahlt markieren: {mark.StatusCode}");

        var detail = await (await client.GetAsync($"/api/v1/invoices/{inv}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("paid", detail.GetProperty("status").GetString());
        Assert.Equal(0, detail.GetProperty("paidCents").GetInt64());
        Assert.Equal(0, detail.GetProperty("openCents").GetInt64());   // NICHT 47.600
        Assert.Equal(47600, detail.GetProperty("grossCents").GetInt64());
    }

    [Fact]
    public async Task Entwurf_nimmt_keine_Zahlung_an()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var id = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var resp = await client.PostAsJsonAsync($"/api/v1/invoices/{id}/payments", new { amountCents = 1000 });
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Betrag_null_oder_negativ_ist_422()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var inv = await IssueInvoice(client, customerId);

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/payments", new { amountCents = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/payments", new { amountCents = -5 })).StatusCode);
    }

    [Fact]
    public async Task Zahlungsdatum_in_der_Zukunft_ist_422()
    {
        // v2-Fund V2-4: `paidOn` wanderte ungeprüft in den Buchungssatz und CSV-Export.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var inv = await IssueInvoice(client, customerId);
        var morgen = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/payments",
                new { amountCents = 1000, paidOn = morgen })).StatusCode);

        // Gegenprobe: ein vergangenes Zahlungsdatum wird angenommen.
        var gestern = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2));
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/payments",
                new { amountCents = 1000, paidOn = gestern })).StatusCode);
    }
}
