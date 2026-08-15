using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>D3 (ADR-0066) — Lager: Artikel anlegen/bearbeiten, Bestandsbewegungen (Zugang/
/// Abgang), Mindestbestand-Flag, Abgang-über-Bestand abgewiesen, office-only, org-scoped.</summary>
public sealed class MaterialEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static object NewMaterial(string name = "Dichtung", decimal minStock = 5, int sale = 250) => new
    {
        name, unit = "Stk", minStock, purchasePriceCents = 100, salePriceCents = sale, active = true,
    };

    [Fact]
    public async Task Anlegen_Zugang_Abgang_Bestand_und_Mindestbestand()
    {
        var (client, _) = await RegisterAsync();

        var created = await client.PostAsJsonAsync("/api/v1/materials", NewMaterial(minStock: 5));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var m = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = m.GetProperty("id").GetGuid();
        Assert.Equal(0m, m.GetProperty("stock").GetDecimal());
        Assert.True(m.GetProperty("isLow").GetBoolean());   // Bestand 0 < Mindest 5

        // Zugang 10 ⇒ Bestand 10, nicht mehr unter Mindest.
        var zugang = await client.PostAsJsonAsync($"/api/v1/materials/{id}/movements",
            new { delta = 10, reason = "purchase", note = "Lieferung" });
        Assert.Equal(HttpStatusCode.OK, zugang.StatusCode);
        var afterIn = await zugang.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10m, afterIn.GetProperty("stock").GetDecimal());
        Assert.False(afterIn.GetProperty("isLow").GetBoolean());

        // Abgang 7 ⇒ Bestand 3, wieder unter Mindest (5).
        var abgang = await client.PostAsJsonAsync($"/api/v1/materials/{id}/movements",
            new { delta = -7, reason = "consumption", note = (string?)null });
        var afterOut = await abgang.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3m, afterOut.GetProperty("stock").GetDecimal());
        Assert.True(afterOut.GetProperty("isLow").GetBoolean());
        Assert.Equal(2, afterOut.GetProperty("movements").GetArrayLength());   // Historie

        // Abgang 5 (mehr als vorhanden) ⇒ 422, Bestand bleibt 3.
        var zuviel = await client.PostAsJsonAsync($"/api/v1/materials/{id}/movements",
            new { delta = -5, reason = "consumption", note = (string?)null });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, zuviel.StatusCode);
        var still = await client.GetFromJsonAsync<JsonElement>($"/api/v1/materials/{id}");
        Assert.Equal(3m, still.GetProperty("stock").GetDecimal());

        // In der Liste taucht der Artikel mit isLow auf.
        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/materials");
        Assert.Contains(list.EnumerateArray(), e => e.GetProperty("id").GetGuid() == id && e.GetProperty("isLow").GetBoolean());
    }

    [Fact]
    public async Task Bearbeiten_aendert_Stammdaten_nicht_den_Bestand()
    {
        var (client, _) = await RegisterAsync();
        var id = (await (await client.PostAsJsonAsync("/api/v1/materials", NewMaterial())).Content
            .ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/materials/{id}/movements", new { delta = 4, reason = "purchase", note = (string?)null });

        var put = await client.PutAsJsonAsync($"/api/v1/materials/{id}",
            new { name = "Dichtung groß", unit = "Stk", minStock = 2, purchasePriceCents = 120, salePriceCents = 300, active = true });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var m = await put.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Dichtung groß", m.GetProperty("name").GetString());
        Assert.Equal(300, m.GetProperty("salePriceCents").GetInt32());
        Assert.Equal(4m, m.GetProperty("stock").GetDecimal());   // Bestand unverändert
    }

    [Fact]
    public async Task Fremde_Org_sieht_das_Material_nicht()
    {
        var (clientA, _) = await RegisterAsync();
        await clientA.PostAsJsonAsync("/api/v1/materials", NewMaterial());
        var (clientB, _) = await RegisterAsync();
        var list = await clientB.GetFromJsonAsync<JsonElement>("/api/v1/materials");
        Assert.Empty(list.EnumerateArray());
    }

    [Fact]
    public async Task Materials_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/materials")).StatusCode);
    }

    /// <summary>Nebenläufigkeit (Totalprüfung, Lost-Update): Zwei GLEICHZEITIGE Abgänge, die
    /// zusammen den Bestand übersteigen, dürfen nicht beide durchgehen. Ohne Zeilensperre läsen
    /// beide denselben Bestand, bestünden die 0-Prüfung und schrieben beide zurück (14 gebucht,
    /// nur 7 abgezogen). Mit FOR-UPDATE gewinnt genau einer; der andere liest danach den
    /// fortgeschriebenen Bestand und wird mit 422 abgewiesen. Deterministisch grün auf dem
    /// gesperrten Pfad — bricht, sobald die Sperre entfällt.</summary>
    [Fact]
    public async Task Gleichzeitige_Abgaenge_ueberbuchen_den_Bestand_nicht()
    {
        var (client, _) = await RegisterAsync();
        var created = await client.PostAsJsonAsync("/api/v1/materials", NewMaterial(name: "Race-Dichtung", minStock: 0));
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/materials/{id}/movements",
            new { delta = 10, reason = "purchase", note = (string?)null });

        // Zwei Abgänge à 7 (zusammen 14 > 10) ECHT gleichzeitig absetzen.
        var move = () => client.PostAsJsonAsync($"/api/v1/materials/{id}/movements",
            new { delta = -7, reason = "consumption", note = (string?)null });
        var res = await Task.WhenAll(move(), move());

        Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));

        // Genau ein Abgang gebucht: Bestand 3, Historie = 1 Zugang + 1 Abgang.
        var final = await client.GetFromJsonAsync<JsonElement>($"/api/v1/materials/{id}");
        Assert.Equal(3m, final.GetProperty("stock").GetDecimal());
        Assert.Equal(2, final.GetProperty("movements").GetArrayLength());
    }
}
