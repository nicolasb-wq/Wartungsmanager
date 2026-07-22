using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>B6b — Objekte/Räume/Anlagen/Katalog + Wartungsplan über HTTP (Vertrag §3/§4).</summary>
public sealed class AssetEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static async Task<Guid> IdOf(HttpResponseMessage r)
        => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

    private async Task<(HttpClient Client, Guid CustomerId, Guid PropertyId)> SeedCustomerProperty()
    {
        var client = await RegisterClientAsync();
        var custId = await IdOf(await client.PostAsJsonAsync("/api/v1/customers",
            new { displayName = "Objektkunde", emailConsent = false }));
        var propId = await IdOf(await client.PostAsJsonAsync($"/api/v1/customers/{custId}/properties",
            new { label = "Hauptgebäude", street = "Weg 1", postalCode = "20095", city = "Hamburg" }));
        return (client, custId, propId);
    }

    [Fact]
    public async Task Objekt_Raum_Anlage_Kette()
    {
        var (client, custId, propId) = await SeedCustomerProperty();

        // Objekt taucht in der Kundenliste auf
        var props = await client.GetFromJsonAsync<JsonElement>($"/api/v1/customers/{custId}/properties");
        Assert.Equal(1, props.GetArrayLength());

        // Raum
        var roomId = await IdOf(await client.PostAsJsonAsync($"/api/v1/properties/{propId}/rooms",
            new { name = "Heizungskeller" }));
        var rooms = await client.GetFromJsonAsync<JsonElement>($"/api/v1/properties/{propId}/rooms");
        Assert.Equal(1, rooms.GetArrayLength());

        // Anlage (mit Raumzuordnung)
        var create = await client.PostAsJsonAsync($"/api/v1/properties/{propId}/assets", new
        {
            label = "Gastherme Keller", roomId, manufacturer = "Vaillant",
            model = "ecoTEC", serialNumber = "SN-42", installedOn = "2020-05-01",
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var asset = await create.Content.ReadFromJsonAsync<JsonElement>();
        var assetId = asset.GetProperty("id").GetGuid();
        Assert.Equal(roomId, asset.GetProperty("roomId").GetGuid());
        Assert.Equal("2020-05-01", asset.GetProperty("installedOn").GetString());

        // Anlage aktualisieren
        var upd = await client.PutAsJsonAsync($"/api/v1/assets/{assetId}", new
        { label = "Gastherme Keller (neu)", roomId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, upd.StatusCode);
        var updated = await upd.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Gastherme Keller (neu)", updated.GetProperty("label").GetString());
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("roomId").ValueKind);
    }

    [Fact]
    public async Task Plan_Lebenszyklus()
    {
        var (client, _, propId) = await SeedCustomerProperty();
        var assetId = await IdOf(await client.PostAsJsonAsync($"/api/v1/properties/{propId}/assets",
            new { label = "WP Luft/Wasser" }));

        // Noch kein Plan ⇒ 404 (Client macht daraus null)
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/assets/{assetId}/plan")).StatusCode);

        // PUT legt an ⇒ {plan, deleted, created}
        var put = await client.PutAsJsonAsync($"/api/v1/assets/{assetId}/plan",
            new { intervalMonths = 12, preferredMonth = 5, lastCompletedOn = (string?)null });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(12, saved.GetProperty("plan").GetProperty("intervalMonths").GetInt32());
        Assert.True(saved.GetProperty("plan").GetProperty("isActive").GetBoolean());
        Assert.True(saved.TryGetProperty("deleted", out _) && saved.TryGetProperty("created", out _));

        // GET liefert jetzt den aktiven Plan
        var get = await client.GetFromJsonAsync<JsonElement>($"/api/v1/assets/{assetId}/plan");
        Assert.Equal(5, get.GetProperty("preferredMonth").GetInt32());

        // generate liefert eine created-Zahl
        var gen = await client.PostAsync($"/api/v1/assets/{assetId}/plan/generate", null);
        Assert.Equal(HttpStatusCode.OK, gen.StatusCode);
        Assert.True((await gen.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32() >= 0);

        // DELETE deaktiviert ⇒ GET wieder 404
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/assets/{assetId}/plan")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/assets/{assetId}/plan")).StatusCode);
        // DELETE ohne Plan bleibt idempotent 204
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/assets/{assetId}/plan")).StatusCode);
    }

    [Fact]
    public async Task Validierung_und_NotFound()
    {
        var (client, custId, propId) = await SeedCustomerProperty();

        // leeres Label ⇒ 422
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync($"/api/v1/customers/{custId}/properties", new { label = "" })).StatusCode);

        // Objekt an unbekannten Kunden ⇒ 404
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync($"/api/v1/customers/{Guid.NewGuid()}/properties",
                new { label = "X" })).StatusCode);

        // ungültiges Intervall ⇒ 422
        var assetId = await IdOf(await client.PostAsJsonAsync($"/api/v1/properties/{propId}/assets",
            new { label = "Kessel" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PutAsJsonAsync($"/api/v1/assets/{assetId}/plan",
                new { intervalMonths = 0, preferredMonth = (int?)null })).StatusCode);

        // Plan auf unbekannter Anlage ⇒ 404
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync($"/api/v1/assets/{Guid.NewGuid()}/plan",
                new { intervalMonths = 12 })).StatusCode);
    }

    [Fact]
    public async Task Katalog_Suche_normalisiert_Umlaute()
    {
        var client = await RegisterClientAsync();

        // Systemkatalog (Migration 004) ist für jede Org sichtbar
        var all = await client.GetFromJsonAsync<JsonElement>("/api/v1/asset-categories");
        Assert.True(all.GetArrayLength() > 5);
        Assert.All(all.EnumerateArray(), c => Assert.True(c.GetProperty("isSystem").GetBoolean()));

        // Parität mit dem Mock (normalizeForSearch: ä→a, NICHT ä→ae): "warmepumpe"
        // und "Wärmepumpe" normalisieren beide zu "warmepumpe" und treffen dieselben.
        // (Der Mock-Kommentar verspricht auch "waermepumpe", die Implementierung
        //  löst das aber nicht ein — die Implementierung ist die Paritäts-Referenz.)
        var ohneUmlaut = await client.GetFromJsonAsync<JsonElement>("/api/v1/asset-categories?search=warmepumpe");
        var mitUmlaut = await client.GetFromJsonAsync<JsonElement>("/api/v1/asset-categories?search=Wärmepumpe");
        Assert.True(ohneUmlaut.GetArrayLength() >= 1);
        Assert.Equal(mitUmlaut.GetArrayLength(), ohneUmlaut.GetArrayLength());
        Assert.All(ohneUmlaut.EnumerateArray(),
            c => Assert.Contains("Wärmepumpe", c.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task RLS_Anlage_einer_fremden_Org_ist_404()
    {
        var (clientA, _, propIdA) = await SeedCustomerProperty();
        var assetIdA = await IdOf(await clientA.PostAsJsonAsync($"/api/v1/properties/{propIdA}/assets",
            new { label = "Nur A" }));

        var clientB = await RegisterClientAsync();
        // B kennt die Anlage von A nicht — weder ändern noch bespielen
        Assert.Equal(HttpStatusCode.NotFound,
            (await clientB.PutAsJsonAsync($"/api/v1/assets/{assetIdA}", new { label = "Hack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await clientB.PutAsJsonAsync($"/api/v1/assets/{assetIdA}/plan", new { intervalMonths = 12 })).StatusCode);
    }
}
