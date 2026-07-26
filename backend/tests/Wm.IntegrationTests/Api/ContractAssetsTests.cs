using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>Wartungsverträge (ADR-0076 P7) — Anlagen-Abdeckung: Anlagen des Kunden sehen, dem Vertrag
/// zuordnen, Fremd-Anlagen ablehnen und aus dem Vertrag Wartungspläne erzeugen (idempotent).</summary>
public sealed class ContractAssetsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<(Guid CustomerId, Guid AssetId)> SeedCustomerWithAsset(Guid orgId, string name = "Anlagenkunde")
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = name };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Haupthaus" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme" };
        await TestData.InTx(ctx, async () => { ctx.AddRange(customer, property, asset); await ctx.SaveChangesAsync(); });
        return (customer.Id, asset.Id);
    }

    private static async Task<Guid> CreateContract(HttpClient client, Guid customerId)
        => (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Wartung", termMonths = 24, priceCents = 30000, billingInterval = "yearly",
            autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

    [Fact]
    public async Task Anlagen_zuordnen_und_Plaene_erzeugen()
    {
        var (client, orgId) = await RegisterAsync();
        var (customerId, assetId) = await SeedCustomerWithAsset(orgId);
        var id = await CreateContract(client, customerId);

        // Abdeckung: die Kundenanlage erscheint, noch nicht im Vertrag, ohne Plan.
        var cover = await (await client.GetAsync($"/api/v1/contracts/{id}/assets")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, cover.GetArrayLength());
        Assert.Equal(assetId, cover[0].GetProperty("assetId").GetGuid());
        Assert.False(cover[0].GetProperty("inContract").GetBoolean());
        Assert.False(cover[0].GetProperty("hasActivePlan").GetBoolean());

        // Zuordnen.
        var after = await (await client.PutAsJsonAsync($"/api/v1/contracts/{id}/assets",
            new { assetIds = new[] { assetId } })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(after[0].GetProperty("inContract").GetBoolean());

        // Plan erzeugen ⇒ created=1; danach hat die Anlage einen aktiven Plan.
        var gen = await (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/assets/plans", new { }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, gen.GetProperty("created").GetInt32());
        var again = await (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/assets/plans", new { }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, again.GetProperty("created").GetInt32());   // idempotent

        var cover2 = await (await client.GetAsync($"/api/v1/contracts/{id}/assets")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(cover2[0].GetProperty("hasActivePlan").GetBoolean());
    }

    [Fact]
    public async Task Fremde_Anlage_wird_abgelehnt()
    {
        var (client, orgId) = await RegisterAsync();
        var (customerId, _) = await SeedCustomerWithAsset(orgId, "Kunde A");
        var (_, fremdAsset) = await SeedCustomerWithAsset(orgId, "Kunde B");
        var id = await CreateContract(client, customerId);

        var resp = await client.PutAsJsonAsync($"/api/v1/contracts/{id}/assets", new { assetIds = new[] { fremdAsset } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Unbekannter_Vertrag_liefert_404()
    {
        var (client, _) = await RegisterAsync();
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/contracts/{Guid.NewGuid()}/assets")).StatusCode);
    }

    // Review-Fix F12: Wird eine Anlage gelöscht (Soft-Delete), müssen ihre Vertrags-Verknüpfungen mit
    // verschwinden — sonst bliebe eine verwaiste service_contract_asset-Zeile für immer liegen.
    [Fact]
    public async Task Anlage_loeschen_entfernt_Vertragsverknuepfung()
    {
        var (client, orgId) = await RegisterAsync();
        var (customerId, assetId) = await SeedCustomerWithAsset(orgId);
        var id = await CreateContract(client, customerId);

        // Anlage dem Vertrag zuordnen ⇒ genau eine Verknüpfung existiert.
        await client.PutAsJsonAsync($"/api/v1/contracts/{id}/assets", new { assetIds = new[] { assetId } });
        Assert.Equal(1L, (long)(await Fx.RawScalar(
            "SELECT count(*) FROM service_contract_asset WHERE asset_id = @a", ("a", assetId)))!);

        // Anlage löschen (ohne If-Match ⇒ kein Löschkonflikt) ⇒ 204.
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/v1/assets/{assetId}")).StatusCode);

        // Die Verknüpfung ist weg (kein Waise).
        Assert.Equal(0L, (long)(await Fx.RawScalar(
            "SELECT count(*) FROM service_contract_asset WHERE asset_id = @a", ("a", assetId)))!);
    }
}
