using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// D1b — Angebots-PDF über HTTP gegen ECHTES Chromium (Node-Playwright-Brücke).
/// Beweist HTML→PDF-Rendering des Angebots, office-only, und die NotFound/401-Fälle.
/// </summary>
public sealed class QuotePdfEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{
    /// <summary>Ohne Chromium wird der echte Render-Fall übersprungen (die 404/401-Fälle
    /// laufen ohne Renderer). WM_CHROMIUM überschreibt den Pfad.</summary>
    private static bool ChromiumAvailable =>
        File.Exists(Environment.GetEnvironmentVariable("WM_CHROMIUM") ?? "/opt/pw-browsers/chromium");

    private async Task<Guid> SeedDefect(Guid orgId)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Familie Sanft",
            Street = "Musterweg 1", PostalCode = "20095", City = "Hamburg" };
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
            Id = Guid.NewGuid(), ProtocolId = protocol.Id, Description = "Wärmetauscher undicht",
            Severity = DefectSeverity.High, RepairRecommended = true, Status = DefectStatus.Open,
        };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task, protocol, defect);
            await ctx.SaveChangesAsync();
        });
        return defect.Id;
    }

    private async Task<Guid> CreateQuote(HttpClient client, Guid defectId)
    {
        var created = await client.PostAsJsonAsync("/api/v1/quotes", new { defectIds = new[] { defectId } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Angebot_liefert_PDF()
    {
        if (!ChromiumAvailable) return;   // ohne Browser übersprungen
        var (client, orgId) = await RegisterAsync();
        var quoteId = await CreateQuote(client, await SeedDefect(orgId));

        // Preis setzen, damit das PDF echte Summen trägt.
        await client.PutAsJsonAsync($"/api/v1/quotes/{quoteId}", new
        {
            lines = new[] { new { description = "Wärmetauscher tauschen", quantity = 1, unitPriceCents = 15000 } },
        });

        var resp = await client.GetAsync($"/api/v1/quotes/{quoteId}/pdf");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/pdf", resp.Content.Headers.ContentType!.MediaType);
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 1000);
    }

    [Fact]
    public async Task Unbekanntes_Angebot_liefert_404()
    {
        var (client, _) = await RegisterAsync();
        var resp = await client.GetAsync($"/api/v1/quotes/{Guid.NewGuid()}/pdf");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Fremde_Org_kommt_nicht_an_das_PDF_404()
    {
        var (clientA, orgA) = await RegisterAsync();
        var quoteId = await CreateQuote(clientA, await SeedDefect(orgA));

        var (clientB, _) = await RegisterAsync();
        var resp = await clientB.GetAsync($"/api/v1/quotes/{quoteId}/pdf");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);   // RLS ⇒ nicht gefunden
    }

    [Fact]
    public async Task PDF_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.GetAsync($"/api/v1/quotes/{Guid.NewGuid()}/pdf")).StatusCode);
    }
}
