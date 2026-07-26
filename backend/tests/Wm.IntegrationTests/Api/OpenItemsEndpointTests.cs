using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>Offene Posten — <c>GET /invoices/open</c> listet nur GESTELLTE (nicht bezahlte/Entwurf/
/// stornierte) Rechnungen, älteste Fälligkeit zuerst, mit Summen (offen gesamt + davon überfällig).
/// Der offene Betrag enthält die fällige Mahngebühr.</summary>
public sealed class OpenItemsEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{

    // Zweitprüfung Etappe 0: Gegenstand dieser Klasse ist die FACHLOGIK (Mahnstufe, Gebühr,
    // offener Betrag, Empfängerwahl) — nicht das Rendern. Ohne Ersatz-Renderer hingen diese
    // Tests an einem echten Chromium und fielen auf dem GitHub-Runner aus (das waren die
    // roten CI-Tests). Das echte Rendern beweisen die PDF-Endpoint-Tests separat.
    protected override bool UseFakePdfRenderer => true;
    private async Task<Guid> SeedCustomer(Guid orgId, string name, string? email = null)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = name, Email = email };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private static async Task<Guid> IssueInvoice(HttpClient client, Guid customerId, int priceCents = 40000)
    {
        var id = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PutAsJsonAsync($"/api/v1/invoices/{id}", new
        {
            title = "Pos", lines = new[] { new { description = "Arbeit", quantity = 1m, unitPriceCents = priceCents } },
        });
        await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        return id;
    }

    private async Task SetDue(Guid orgId, Guid invoiceId, DateOnly due)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () => await ctx.Invoices
            .Where(i => i.Id == invoiceId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.DueOn, due)));
    }

    [Fact]
    public async Task Listet_nur_gestellte_offene_Rechnungen_sortiert_mit_Summen()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId, "Kunde");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var overdue = await IssueInvoice(client, customerId);      // gestellt, überfällig
        await SetDue(orgId, overdue, today.AddDays(-7));
        var future = await IssueInvoice(client, customerId);       // gestellt, nicht überfällig
        await SetDue(orgId, future, today.AddDays(30));

        // Ein Entwurf und eine bezahlte Rechnung dürfen NICHT auftauchen.
        await client.PostAsJsonAsync("/api/v1/invoices", new { customerId });
        var paid = await IssueInvoice(client, customerId);
        await client.PostAsJsonAsync($"/api/v1/invoices/{paid}/status", new { status = "paid" });

        var body = await (await client.GetAsync("/api/v1/invoices/open")).Content.ReadFromJsonAsync<JsonElement>();
        var items = body.GetProperty("items");
        Assert.Equal(2, body.GetProperty("count").GetInt32());
        Assert.Equal(1, body.GetProperty("overdueCount").GetInt32());
        // Sortierung: überfällige (frühere Fälligkeit) zuerst.
        Assert.Equal(overdue, items[0].GetProperty("id").GetGuid());
        Assert.Equal(future, items[1].GetProperty("id").GetGuid());
        // Summen: offen gesamt = 2 × brutto (47.600), davon überfällig = 1 × brutto.
        Assert.Equal(2 * 47600, body.GetProperty("openTotalCents").GetInt64());
        Assert.Equal(47600, body.GetProperty("overdueOpenCents").GetInt64());
    }

    [Fact]
    public async Task Offener_Betrag_enthaelt_die_Mahngebuehr()
    {
        var (client, orgId) = await RegisterAsync();
        // Testmodus + Betriebsadresse, damit die Mahnung ohne Kunden-E-Mail versendbar ist.
        await using (var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId }))
            await TestData.InTx(ctx, async () => await ctx.Organizations.Where(o => o.Id == orgId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Email, "betrieb@test.de")
                    .SetProperty(o => o.ExternalMailTestMode, true)
                    .SetProperty(o => o.ReminderFeeCents, 500)));
        var customerId = await SeedCustomer(orgId, "Kunde", "kunde@test.de");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var inv = await IssueInvoice(client, customerId);
        await SetDue(orgId, inv, today.AddDays(-10));
        // Zweimal mahnen ⇒ 1. Mahnung (Stufe 2), Mahngebühr 500.
        await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/reminder", new { subject = "E", body = "B" });
        await client.PostAsJsonAsync($"/api/v1/invoices/{inv}/reminder", new { subject = "M", body = "B" });

        var body = await (await client.GetAsync("/api/v1/invoices/open")).Content.ReadFromJsonAsync<JsonElement>();
        var row = body.GetProperty("items")[0];
        Assert.Equal(500, row.GetProperty("reminderFeeCents").GetInt64());
        Assert.Equal(47600 + 500, row.GetProperty("openCents").GetInt64());
        Assert.Equal(47600 + 500, body.GetProperty("overdueOpenCents").GetInt64());
    }
}
