using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// C2 — PDF-Endpoint über HTTP gegen ECHTES Chromium (Node-Playwright-Brücke).
/// Beweist HTML→PDF-Rendering, Cache in protocol_pdf und die Draft/NotFound-Fälle.
/// </summary>
public sealed class PdfEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{
    /// <summary>Der echte Render-Test braucht Chromium; ohne wird er übersprungen
    /// (die 409/404-Fälle laufen ohne Renderer). WM_CHROMIUM überschreibt den Pfad.</summary>
    private static bool ChromiumAvailable =>
        File.Exists(Environment.GetEnvironmentVariable("WM_CHROMIUM") ?? "/opt/pw-browsers/chromium");

    private async Task<Guid> SeedProtocol(Guid orgId, ProtocolStatus status)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Bäckerei Petersen",
            Street = "Hauptstr. 1", PostalCode = "20095", City = "Hamburg" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Filiale",
            City = "Hamburg" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme Keller" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Completed,
            DueFrom = new DateOnly(2027, 7, 1), DueUntil = new DateOnly(2027, 7, 31),
        };
        // Wie der echte Flow (B6d): Items werden im DRAFT angelegt, DANN wird das
        // Protokoll auf completed gesetzt — sonst blockt der Item-Freeze-Trigger
        // den Item-INSERT in ein bereits abgeschlossenes Protokoll.
        var protocol = new Protocol
        {
            Id = Guid.NewGuid(), TaskId = task.Id, Status = ProtocolStatus.Draft,
            SignerName = "Herr Petersen", CustomerAbsent = false, StartedAt = DateTimeOffset.UtcNow,
        };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task, protocol);
            ctx.AddRange(
                new ProtocolItem { Id = Guid.NewGuid(), ProtocolId = protocol.Id, Position = 10,
                    Label = "Sichtprüfung", Result = ProtocolItemResult.Ok },
                new ProtocolItem { Id = Guid.NewGuid(), ProtocolId = protocol.Id, Position = 20,
                    Label = "Abgasmessung CO2", ItemType = ChecklistItemType.Measurement,
                    Result = ProtocolItemResult.Ok, MeasuredValue = 9.4m, Unit = "%" });
            await ctx.SaveChangesAsync();
        });

        if (status == ProtocolStatus.Completed)
            await TestData.InTx(ctx, () => ctx.Protocols
                .Where(p => p.Id == protocol.Id && p.Status == ProtocolStatus.Draft)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Status, ProtocolStatus.Completed)
                    .SetProperty(p => p.ContentHash, "abc123def456")
                    .SetProperty(p => p.CompletedAt, DateTimeOffset.UtcNow)));
        return protocol.Id;
    }

    [Fact]
    public async Task Abgeschlossenes_Protokoll_liefert_PDF_und_cacht()
    {
        if (!ChromiumAvailable) return;   // ohne Browser übersprungen (siehe ChromiumAvailable)
        var (client, orgId) = await RegisterAsync();
        var protocolId = await SeedProtocol(orgId, ProtocolStatus.Completed);

        var resp = await client.GetAsync($"/api/v1/protocols/{protocolId}/pdf");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/pdf", resp.Content.Headers.ContentType!.MediaType);
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));   // PDF-Magic
        Assert.True(bytes.Length > 1000);

        // Zweiter Abruf ⇒ aus dem Cache (protocol_pdf hat genau einen Eintrag)
        var again = await client.GetAsync($"/api/v1/protocols/{protocolId}/pdf");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1L, await Fx.RawScalar(
            "SELECT count(*) FROM protocol_pdf WHERE protocol_id = @p", ("p", protocolId)));
    }

    [Fact]
    public async Task Entwurf_liefert_409()
    {
        var (client, orgId) = await RegisterAsync();
        var draftId = await SeedProtocol(orgId, ProtocolStatus.Draft);

        var resp = await client.GetAsync($"/api/v1/protocols/{draftId}/pdf");
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Unbekanntes_Protokoll_liefert_404()
    {
        var client = await RegisterClientAsync();
        var resp = await client.GetAsync($"/api/v1/protocols/{Guid.NewGuid()}/pdf");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }
}
