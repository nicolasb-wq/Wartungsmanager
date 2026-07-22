using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ADR-0029 (DSGVO-Auskunft, Art. 15): GET /customers/{id}/export liefert den
/// vollständigen personenbezogenen Datenbestand des Kunden als JSON — Stammdaten,
/// Objekte (Adresse/Zugangswissen), Wartungshistorie (Unterschrift, Freitexte) und
/// Versandjournal. Admin-gated, auditiert; fremde Org ⇒ 404.
/// </summary>
public sealed class GdprExportTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");
    private const string Sig = "data:image/png;base64,iVBORw0KGgo=";

    private async Task<(HttpClient Client, Guid CustomerId, Guid TaskId)> Seed()
    {
        var (client, orgId) = await RegisterAsync();
        var customer = new Customer
        {
            Id = Guid.NewGuid(), DisplayName = "Max Mustermann", Email = "max@example.de",
            Phone = "+49 40 12345", Street = "Musterweg 1", City = "Hamburg", Notes = "VIP-Kunde",
        };
        var property = new Property
        {
            Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Filiale",
            Street = "Musterweg 1", City = "Hamburg", AccessNotes = "Schlüssel bei Frau Müller",
        };
        var catId = (Guid)(await Fx.RawScalar(
            "SELECT id FROM asset_category WHERE name = @n AND organization_id IS NULL",
            ("n", "Gastherme / Gas-Brennwertgerät")))!;
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Therme", AssetCategoryId = catId };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Scheduled,
            DueFrom = new DateOnly(2027, 7, 1), DueUntil = new DateOnly(2027, 7, 31),
        };
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task);
            await ctx.SaveChangesAsync();
        });
        return (client, customer.Id, task.Id);
    }

    private async Task<HttpClient> ClientForRoleAsync(HttpClient admin, string role)
    {
        var email = $"{role}-{Guid.NewGuid():N}@test.de";
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = $"{role} Nutzer", role, password = "geheim-123456" })).StatusCode);
        var client = Factory.CreateClient();
        var token = (await (await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = "geheim-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Export_enthaelt_Stammdaten_Objekt_und_eingefrorene_Wartungshistorie()
    {
        var (client, customerId, taskId) = await Seed();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();
        await client.PatchAsync($"/api/v1/protocols/{pid}/items/{itemId}", JsonContent.Create(new
        {
            result = "defect",
            defect = new { description = "Riss bei Familie Mustermann", severity = "high", repairRecommended = true },
        }));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "Max Mustermann", customerAbsent = false, completedOn = Today, signatureDataUrl = Sig })).StatusCode);

        var resp = await client.GetAsync($"/api/v1/customers/{customerId}/export");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Contains("attachment", resp.Content.Headers.ContentDisposition?.ToString() ?? "");
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();

        // Stammdaten
        Assert.Equal("Max Mustermann", json.GetProperty("customer").GetProperty("displayName").GetString());
        Assert.Equal("max@example.de", json.GetProperty("customer").GetProperty("email").GetString());
        // Objekt inkl. Zugangswissen
        var prop = json.GetProperty("properties")[0];
        Assert.Equal("Schlüssel bei Frau Müller", prop.GetProperty("accessNotes").GetString());
        Assert.Equal("Therme", prop.GetProperty("assets")[0].GetProperty("label").GetString());
        // Wartungshistorie: Unterschrift + Mangel-Freitext
        var proto = json.GetProperty("maintenanceHistory")[0];
        Assert.Equal("Max Mustermann", proto.GetProperty("signerName").GetString());
        Assert.True(proto.GetProperty("hasSignature").GetBoolean());
        Assert.Equal("Therme", proto.GetProperty("assetLabel").GetString());
        var mangelPunkt = proto.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("defectDescription").ValueKind != JsonValueKind.Null);
        Assert.Equal("Riss bei Familie Mustermann", mangelPunkt.GetProperty("defectDescription").GetString());
    }

    [Fact]
    public async Task Export_fremder_Org_ist_404()
    {
        var (_, customerId, _) = await Seed();
        var other = await RegisterClientAsync();
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.GetAsync($"/api/v1/customers/{customerId}/export")).StatusCode);
    }

    [Fact]
    public async Task Export_braucht_Admin_Rolle()
    {
        var (client, customerId, _) = await Seed();
        var tech = await ClientForRoleAsync(client, "technician");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.GetAsync($"/api/v1/customers/{customerId}/export")).StatusCode);
    }

    // ---- PDF-Variante (ADR-0042): dieselbe Datenbasis, gerendert über Chromium ----

    private static bool ChromiumAvailable =>
        File.Exists(Environment.GetEnvironmentVariable("WM_CHROMIUM") ?? "/opt/pw-browsers/chromium");

    [Fact]
    public async Task Export_Pdf_liefert_echtes_PDF()
    {
        if (!ChromiumAvailable) return;   // ohne Browser übersprungen (wie PdfEndpointTests)
        var (client, customerId, _) = await Seed();

        var resp = await client.GetAsync($"/api/v1/customers/{customerId}/export.pdf");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("application/pdf", resp.Content.Headers.ContentType!.MediaType);
        Assert.Contains("attachment", resp.Content.Headers.ContentDisposition?.ToString() ?? "");
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));   // PDF-Magic
        Assert.True(bytes.Length > 1000);
    }

    [Fact]
    public async Task Export_Pdf_fremder_Org_ist_404()
    {
        var (_, customerId, _) = await Seed();
        var other = await RegisterClientAsync();
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.GetAsync($"/api/v1/customers/{customerId}/export.pdf")).StatusCode);
    }

    [Fact]
    public async Task Export_Pdf_braucht_Admin_Rolle()
    {
        var (client, customerId, _) = await Seed();
        var tech = await ClientForRoleAsync(client, "technician");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.GetAsync($"/api/v1/customers/{customerId}/export.pdf")).StatusCode);
    }
}
