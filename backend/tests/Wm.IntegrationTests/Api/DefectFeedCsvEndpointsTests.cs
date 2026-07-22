using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>B6e — Verkaufschancen (§7), ICS-Feed-URL (§8), CSV Import/Export (§9).</summary>
public sealed class DefectFeedCsvEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    // ---- §7 Defects ----
    [Fact]
    public async Task Defects_Pipeline_und_Statuswechsel()
    {
        var (client, orgId) = await RegisterAsync();
        var defectId = await SeedDefect(orgId, "Gastherme Keller", "Bäckerei Petersen",
            DefectSeverity.High, repairRecommended: true, DefectStatus.Open);

        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/defects");
        Assert.Equal(1, list.GetArrayLength());
        var d = list[0];
        Assert.Equal(defectId, d.GetProperty("id").GetGuid());
        Assert.Equal("Gastherme Keller", d.GetProperty("assetLabel").GetString());
        Assert.Equal("Bäckerei Petersen", d.GetProperty("customerName").GetString());
        Assert.Equal("high", d.GetProperty("severity").GetString());

        // open → quoted erlaubt ⇒ 200
        var ok = await client.PostAsJsonAsync($"/api/v1/defects/{defectId}/status", new { target = "quoted" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("quoted",
            (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // quoted → open erlaubt, aber open → done verboten ⇒ 409
        await client.PostAsJsonAsync($"/api/v1/defects/{defectId}/status", new { target = "open" });
        var conflict = await client.PostAsJsonAsync($"/api/v1/defects/{defectId}/status", new { target = "done" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        // unbekannter Mangel ⇒ 404
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync($"/api/v1/defects/{Guid.NewGuid()}/status", new { target = "quoted" })).StatusCode);
    }

    // ---- §8 Feed ----
    [Fact]
    public async Task FeedUrl_Ausgeben_Rotieren_und_anonymer_Abruf()
    {
        var client = await RegisterClientAsync();

        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me/feed-url");
        var url = me.GetProperty("url").GetString()!;
        Assert.Contains("/feed/", url);
        var token = url[(url.IndexOf("/feed/", StringComparison.Ordinal) + 6)..].Replace(".ics", "");

        // Anonymer Abruf (ohne Auth-Header) liefert gültiges ICS
        var anon = Factory.CreateClient();
        var feed = await anon.GetAsync($"/feed/{token}.ics");
        Assert.Equal(HttpStatusCode.OK, feed.StatusCode);
        Assert.Equal("text/calendar", feed.Content.Headers.ContentType!.MediaType);
        Assert.Contains("BEGIN:VCALENDAR", await feed.Content.ReadAsStringAsync());

        // Rotieren macht die alte URL ungültig
        var rotated = await client.PostAsync("/api/v1/me/feed-url/rotate", null);
        var newUrl = (await rotated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        Assert.NotEqual(url, newUrl);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/feed/{token}.ics")).StatusCode);

        // Kaputter Token ⇒ 404 (keine Details)
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/feed/kaputt.ics")).StatusCode);
    }

    // ---- §9 CSV ----
    [Fact]
    public async Task Csv_Export_mit_BOM_und_Header()
    {
        var client = await RegisterClientAsync();
        await client.PostAsJsonAsync("/api/v1/customers",
            new { displayName = "Zeta GmbH", city = "Hamburg", postalCode = "20095", emailConsent = false });

        var resp = await client.GetAsync("/api/v1/customers/export.csv");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("text/csv", resp.Content.Headers.ContentType!.MediaType);
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);   // UTF-8-BOM
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("Name", text);
        Assert.Contains("Zeta GmbH", text);
    }

    [Fact]
    public async Task Csv_Import_zaehlt_importiert_uebersprungen_und_Fehler()
    {
        var client = await RegisterClientAsync();

        // Eine valide, eine Namenlose (Fehler), Header mit Name/PLZ/Ort
        var csv = "Name;PLZ;Ort\nBäckerei Müller;20095;Hamburg\n;22763;Hamburg\n";
        var first = await ImportCsv(client, csv);
        Assert.Equal(1, first.GetProperty("imported").GetInt32());
        Assert.Equal(1, first.GetProperty("skipped").GetInt32());   // die namenlose Zeile
        Assert.True(first.GetProperty("errors").GetArrayLength() >= 1);

        // Erneuter Import derselben validen Zeile ⇒ Duplikat (Name+PLZ) übersprungen
        var second = await ImportCsv(client, "Name;PLZ;Ort\nBäckerei Müller;20095;Hamburg\n");
        Assert.Equal(0, second.GetProperty("imported").GetInt32());
        Assert.Equal(1, second.GetProperty("skipped").GetInt32());
    }

    // ---- Helfer ----

    private static async Task<JsonElement> ImportCsv(HttpClient client, string csv)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(fileContent, "file", "kunden.csv");
        var resp = await client.PostAsync("/api/v1/customers/import", form);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<Guid> SeedDefect(
        Guid orgId, string assetLabel, string customerName,
        DefectSeverity severity, bool repairRecommended, DefectStatus status)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = customerName };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = assetLabel };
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
            Severity = severity, RepairRecommended = repairRecommended, Status = status,
        };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task, protocol, defect);
            await ctx.SaveChangesAsync();
        });
        return defect.Id;
    }
}
