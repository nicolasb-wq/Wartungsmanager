using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Wm.Api.Feed;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>A3 (ADR-0068) — Rechtstexte: GET/PUT admin-only, Trim/Null, org-scoped; und der
/// Durchstich, dass Impressum + Datenschutz auf der login-losen Kunden-Portalseite
/// (Terminverschiebung) erscheinen, AGB aber nicht.</summary>
public sealed class LegalEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private byte[] ServerSecret => Factory.Services.GetRequiredService<FeedOptions>().Secret;
    private string Token(Guid taskId) => RescheduleToken.Create(taskId, ServerSecret, DateTimeOffset.UtcNow);

    [Fact]
    public async Task Default_leer_dann_setzen_und_wieder_lesen()
    {
        var (client, _) = await RegisterAsync();   // Admin

        var start = await client.GetFromJsonAsync<JsonElement>("/api/v1/org/legal");
        Assert.Equal(JsonValueKind.Null, start.GetProperty("impressum").ValueKind);

        var put = await client.PutAsJsonAsync("/api/v1/org/legal", new
        {
            impressum = "Muster GmbH\nHandwerkerweg 5\n20095 Hamburg",
            datenschutz = "Verantwortlich: Muster GmbH …",
            agb = "   ",   // nur Leerzeichen ⇒ null
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("Muster GmbH", saved.GetProperty("impressum").GetString());
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("agb").ValueKind);   // getrimmt ⇒ null

        var again = await client.GetFromJsonAsync<JsonElement>("/api/v1/org/legal");
        Assert.Contains("20095 Hamburg", again.GetProperty("impressum").GetString());
    }

    [Fact]
    public async Task Fremde_Org_sieht_die_Texte_nicht()
    {
        var (clientA, _) = await RegisterAsync();
        await clientA.PutAsJsonAsync("/api/v1/org/legal", new { impressum = "A-Impressum" });

        var (clientB, _) = await RegisterAsync();
        var b = await clientB.GetFromJsonAsync<JsonElement>("/api/v1/org/legal");
        Assert.Equal(JsonValueKind.Null, b.GetProperty("impressum").ValueKind);   // strikt org-scoped
    }

    [Fact]
    public async Task Ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/org/legal")).StatusCode);
    }

    [Fact]
    public async Task Impressum_und_Datenschutz_erscheinen_auf_der_Portalseite_AGB_nicht()
    {
        var (client, orgId) = await RegisterAsync();
        await client.PutAsJsonAsync("/api/v1/org/legal", new
        {
            impressum = "Muster Heizungsbau GmbH — Impressum",
            datenschutz = "Datenschutz: Verantwortlich ist die Muster Heizungsbau GmbH.",
            agb = "AGB-Text nur intern",
        });

        // Fällige Aufgabe in dieser Org seeden (für einen gültigen Verschiebe-Token).
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Erika Beispiel", City = "Hamburg" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt", PostalCode = "20095" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme Keller" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask { Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Due,
            DueFrom = today.AddDays(3), DueUntil = today.AddDays(30) };
        await using (var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId }))
            await TestData.InTx(ctx, async () =>
            {
                ctx.AddRange(customer, property, asset, plan, task);
                await ctx.SaveChangesAsync();
            });

        var pub = Factory.CreateClient();   // OHNE Auth — login-los
        var v = await (await pub.GetAsync($"/reschedule/{Token(task.Id)}")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Contains("Impressum", v.GetProperty("impressum").GetString());
        Assert.Contains("Datenschutz", v.GetProperty("datenschutz").GetString());
        // AGB gehören nicht auf die Portalseite — das DTO hat dafür kein Feld.
        Assert.False(v.TryGetProperty("agb", out _));
    }
}
