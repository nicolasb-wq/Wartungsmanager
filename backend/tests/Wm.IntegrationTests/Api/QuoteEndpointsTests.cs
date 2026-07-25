using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>D1 (ADR-0060) — Angebote: aus offenem Mangel erzeugen (Mangel ⇒ „angeboten"),
/// Positionen/Summen (Cent, MwSt), Statusfluss, office-only.</summary>
public sealed class QuoteEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<(Guid DefectId, string Customer)> SeedDefect(Guid orgId, DefectStatus status = DefectStatus.Open)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var name = $"Kunde {Guid.NewGuid():N}";
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = name };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Completed,
            DueFrom = new DateOnly(2027, 7, 1), DueUntil = new DateOnly(2027, 7, 31),
        };
        var protocol = new Protocol
        {
            Id = Guid.NewGuid(), TaskId = task.Id, Status = ProtocolStatus.Completed,
            ContentHash = "seed", StartedAt = DateTimeOffset.UtcNow, CompletedAt = DateTimeOffset.UtcNow,
        };
        var defect = new Defect
        {
            Id = Guid.NewGuid(), ProtocolId = protocol.Id, Description = "Wärmetauscher verrußt",
            Severity = DefectSeverity.Medium, RepairRecommended = true, Status = status,
        };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task, protocol, defect);
            await ctx.SaveChangesAsync();
        });
        return (defect.Id, name);
    }

    [Fact]
    public async Task Aus_Mangel_erzeugt_Angebot_Mangel_wird_angeboten_und_Summen_stimmen()
    {
        var (client, orgId) = await RegisterAsync();   // Admin ⇒ office-Policy
        var (defectId, customer) = await SeedDefect(orgId);

        // Erzeugen aus dem Mangel.
        var created = await client.PostAsJsonAsync("/api/v1/quotes", new { defectIds = new[] { defectId } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var q = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, q.GetProperty("number").GetInt32());              // erste Nummer
        Assert.Equal(customer, q.GetProperty("customerName").GetString());
        Assert.Equal("draft", q.GetProperty("status").GetString());
        Assert.Equal(1, q.GetProperty("lines").GetArrayLength());
        var quoteId = q.GetProperty("id").GetGuid();

        // Mangel steht nun auf „angeboten" (roh in der DB, RLS-Bypass).
        var defStatus = await Fx.RawScalar("SELECT status FROM defect WHERE id = @p", ("p", defectId));
        Assert.Equal("quoted", (string)defStatus!);

        // Positionen mit Preisen setzen ⇒ Netto 2×10,00 = 20,00 €, MwSt 19% = 3,80 €, Brutto 23,80 €.
        var put = await client.PutAsJsonAsync($"/api/v1/quotes/{quoteId}", new
        {
            title = "Reparatur Wärmetauscher",
            lines = new[] { new { description = "Reinigung + Dichtung", quantity = 2, unitPriceCents = 1000 } },
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var upd = await put.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2000, upd.GetProperty("subtotalCents").GetInt32());
        Assert.Equal(380, upd.GetProperty("taxCents").GetInt32());
        Assert.Equal(2380, upd.GetProperty("grossCents").GetInt32());

        // Statusfluss: draft → sent ok; draft → accepted (Sprung) 422.
        var jump = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/status", new { status = "accepted" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, jump.StatusCode);   // noch draft
        var sent = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/status", new { status = "sent" });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal("sent", (await sent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // Nach dem Versand ist der Entwurf nicht mehr editierbar ⇒ 409.
        var editSent = await client.PutAsJsonAsync($"/api/v1/quotes/{quoteId}",
            new { lines = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Conflict, editSent.StatusCode);

        // Liste enthält das Angebot.
        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/quotes?page=1&pageSize=20");
        Assert.True(list.GetProperty("total").GetInt32() >= 1);
    }

    [Fact]
    public async Task Nicht_offener_Mangel_wird_abgewiesen_422()
    {
        var (client, orgId) = await RegisterAsync();
        var (defectId, _) = await SeedDefect(orgId, DefectStatus.Dismissed);
        var r = await client.PostAsJsonAsync("/api/v1/quotes", new { defectIds = new[] { defectId } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task Ohne_Kunde_und_ohne_Maengel_ist_422()
    {
        var (client, _) = await RegisterAsync();
        var r = await client.PostAsJsonAsync("/api/v1/quotes", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task Fremde_Org_sieht_das_Angebot_nicht()
    {
        var (clientA, orgA) = await RegisterAsync();
        var (defectId, _) = await SeedDefect(orgA);
        await clientA.PostAsJsonAsync("/api/v1/quotes", new { defectIds = new[] { defectId } });

        var (clientB, _) = await RegisterAsync();
        var listB = await clientB.GetFromJsonAsync<JsonElement>("/api/v1/quotes?page=1&pageSize=20");
        Assert.Equal(0, listB.GetProperty("total").GetInt32());   // strikt org-scoped
    }

    [Fact]
    public async Task Quotes_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/quotes")).StatusCode);
    }
}
