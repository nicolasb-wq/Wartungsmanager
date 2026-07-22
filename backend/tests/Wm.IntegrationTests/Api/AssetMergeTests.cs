using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ADR-0023 — Offline-Schreiben von Anlagen: feldweiser Merge (PATCH) + Tombstone-
/// Löschung mit Löschkonflikt. Beweist: disjunkte Feld-Edits mergen konfliktfrei;
/// „beide ändern DASSELBE Feld" löst per LWW auf und MELDET den Konflikt; Löschen
/// einer zwischenzeitlich geänderten Anlage ist 409.
/// </summary>
public sealed class AssetMergeTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static async Task<Guid> IdOf(HttpResponseMessage r)
        => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

    private async Task<(HttpClient Client, Guid PropertyId)> Seed()
    {
        var client = await RegisterClientAsync();
        var custId = await IdOf(await client.PostAsJsonAsync("/api/v1/customers",
            new { displayName = "Kunde", emailConsent = false }));
        var propId = await IdOf(await client.PostAsJsonAsync($"/api/v1/customers/{custId}/properties",
            new { label = "Objekt" }));
        return (client, propId);
    }

    private static async Task<(Guid Id, DateTimeOffset UpdatedAt)> ReadAsset(HttpResponseMessage r)
    {
        var a = await r.Content.ReadFromJsonAsync<JsonElement>();
        return (a.GetProperty("id").GetGuid(), a.GetProperty("updatedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Disjunkte_Feld_Edits_mergen_konfliktfrei()
    {
        var (client, propId) = await Seed();
        var (assetId, _) = ReadAsset(await client.PostAsJsonAsync($"/api/v1/properties/{propId}/assets",
            new { label = "Therme", serialNumber = "S0", manufacturer = "Vaillant" })).Result;

        // Jemand ändert serverseitig die Seriennummer (S0 → S1).
        var srv = await client.PatchAsJsonAsync($"/api/v1/assets/{assetId}", new
        {
            changedFields = new[] { "serialNumber" },
            @base = new { serialNumber = "S0" },
            patch = new { serialNumber = "S1" },
            editedAt = DateTimeOffset.UtcNow,
        });
        Assert.Equal(HttpStatusCode.OK, srv.StatusCode);

        // Ein (evtl. offline gewesener) Client ändert ein ANDERES Feld (label), Base = alt.
        var mine = await client.PatchAsJsonAsync($"/api/v1/assets/{assetId}", new
        {
            changedFields = new[] { "label" },
            @base = new { label = "Therme" },
            patch = new { label = "Therme (Keller)" },
            editedAt = DateTimeOffset.UtcNow,
        });
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        var body = await mine.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(body.GetProperty("conflicts").EnumerateArray());              // kein Konflikt
        Assert.Equal("Therme (Keller)", body.GetProperty("asset").GetProperty("label").GetString());
        Assert.Equal("S1", body.GetProperty("asset").GetProperty("serialNumber").GetString()); // S1 überlebt
    }

    [Fact]
    public async Task Gleiches_Feld_geaendert_loest_per_LWW_auf_und_meldet_Konflikt()
    {
        var (client, propId) = await Seed();
        var assetId = await IdOf(await client.PostAsJsonAsync($"/api/v1/properties/{propId}/assets",
            new { label = "Kessel", serialNumber = "S0" }));

        // Server setzt serial → S1 (jetzt aktuell).
        await client.PatchAsJsonAsync($"/api/v1/assets/{assetId}", new
        {
            changedFields = new[] { "serialNumber" },
            @base = new { serialNumber = "S0" },
            patch = new { serialNumber = "S1" },
            editedAt = DateTimeOffset.UtcNow,
        });

        // ÄLTERE Client-Änderung am SELBEN Feld (Base = S0, editedAt in der Vergangenheit)
        // ⇒ Konflikt, Server (neuer) gewinnt ⇒ S1 bleibt, aber gemeldet.
        var stale = await client.PatchAsJsonAsync($"/api/v1/assets/{assetId}", new
        {
            changedFields = new[] { "serialNumber" },
            @base = new { serialNumber = "S0" },
            patch = new { serialNumber = "S2" },
            editedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
        });
        var sb = await stale.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("serialNumber", sb.GetProperty("conflicts").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("S1", sb.GetProperty("asset").GetProperty("serialNumber").GetString());

        // NEUERE Client-Änderung am SELBEN Feld (editedAt in der Zukunft) ⇒ Konflikt,
        // Client gewinnt ⇒ S3, ebenfalls gemeldet.
        var fresh = await client.PatchAsJsonAsync($"/api/v1/assets/{assetId}", new
        {
            changedFields = new[] { "serialNumber" },
            @base = new { serialNumber = "S0" },
            patch = new { serialNumber = "S3" },
            editedAt = DateTimeOffset.UtcNow.AddMinutes(10),
        });
        var fb = await fresh.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("serialNumber", fb.GetProperty("conflicts").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("S3", fb.GetProperty("asset").GetProperty("serialNumber").GetString());
    }

    [Fact]
    public async Task Loeschen_einer_zwischenzeitlich_geaenderten_Anlage_ist_409()
    {
        var (client, propId) = await Seed();
        var (assetId, createdAt) = await ReadAsset(
            await client.PostAsJsonAsync($"/api/v1/properties/{propId}/assets", new { label = "Alt" }));

        // Server ändert die Anlage (updated_at wandert nach vorn).
        var upd = await client.PatchAsJsonAsync($"/api/v1/assets/{assetId}", new
        {
            changedFields = new[] { "label" },
            @base = new { label = "Alt" },
            patch = new { label = "Neu" },
            editedAt = DateTimeOffset.UtcNow,
        });
        var newUpdatedAt = (await upd.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("asset").GetProperty("updatedAt").GetDateTimeOffset();

        // Löschen auf Basis des ALTEN Stands ⇒ 409 Löschkonflikt.
        var stamp = Uri.EscapeDataString(createdAt.ToString("o"));
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.DeleteAsync($"/api/v1/assets/{assetId}?baseUpdatedAt={stamp}")).StatusCode);

        // Löschen auf Basis des AKTUELLEN Stands ⇒ 204, danach aus der Liste weg.
        var cur = Uri.EscapeDataString(newUpdatedAt.ToString("o"));
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/v1/assets/{assetId}?baseUpdatedAt={cur}")).StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>($"/api/v1/properties/{propId}/assets");
        Assert.Equal(0, list.GetArrayLength());

        // Erneutes Ändern/Löschen einer getombstoneten Anlage ⇒ 404.
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.DeleteAsync($"/api/v1/assets/{assetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"/api/v1/assets/{assetId}", new
        {
            changedFields = new[] { "label" },
            @base = new { label = "Neu" },
            patch = new { label = "X" },
            editedAt = DateTimeOffset.UtcNow,
        })).StatusCode);
    }
}
