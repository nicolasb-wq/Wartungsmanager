using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>B6a — Kunden-Endpoints über die volle HTTP-Pipeline (Vertrag §2).</summary>
public sealed class CustomerEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Ohne_Token_ist_die_Kundenliste_401()
    {
        var anon = Factory.CreateClient();
        var resp = await anon.GetAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Create_Get_Update_Delete_Vollzyklus()
    {
        var client = await RegisterClientAsync();

        // CREATE → 201
        var create = await client.PostAsJsonAsync("/api/v1/customers", new
        {
            displayName = "Bäckerei Petersen", email = "info@petersen.de", phone = "040-123",
            street = "Hauptstr. 1", postalCode = "20095", city = "Hamburg",
            emailConsent = true, notes = "Stammkunde",
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("Bäckerei Petersen", created.GetProperty("displayName").GetString());
        Assert.True(created.GetProperty("emailConsent").GetBoolean());

        // GET → 200
        var get = await client.GetFromJsonAsync<JsonElement>($"/api/v1/customers/{id}");
        Assert.Equal("info@petersen.de", get.GetProperty("email").GetString());

        // UPDATE → 200
        var update = await client.PutAsJsonAsync($"/api/v1/customers/{id}", new
        {
            displayName = "Bäckerei Petersen KG", email = (string?)null, phone = (string?)null,
            street = (string?)null, postalCode = (string?)null, city = "Hamburg",
            emailConsent = false, notes = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await update.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Bäckerei Petersen KG", updated.GetProperty("displayName").GetString());
        Assert.False(updated.GetProperty("emailConsent").GetBoolean());
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("email").ValueKind);

        // DELETE → 204, danach GET → 404 (Soft-Delete verschwindet)
        var del = await client.DeleteAsync($"/api/v1/customers/{id}");
        Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/customers/{id}")).StatusCode);

        // Zweites DELETE → 404 (schon gelöscht)
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/v1/customers/{id}")).StatusCode);
    }

    [Fact]
    public async Task Validierung_liefert_422_mit_Feldfehlern()
    {
        var client = await RegisterClientAsync();
        var resp = await client.PostAsJsonAsync("/api/v1/customers", new
        {
            displayName = "", email = "kein-email", postalCode = "123",
            emailConsent = false,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        var errors = body.GetProperty("errors");
        Assert.True(errors.TryGetProperty("displayName", out _));
        Assert.True(errors.TryGetProperty("email", out _));
        Assert.True(errors.TryGetProperty("postalCode", out _));
    }

    [Fact]
    public async Task Update_unbekannte_Id_liefert_404()
    {
        var client = await RegisterClientAsync();
        var resp = await client.PutAsJsonAsync($"/api/v1/customers/{Guid.NewGuid()}", new
        {
            displayName = "Egal", emailConsent = false,
        });
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Suche_und_Pagination()
    {
        var client = await RegisterClientAsync();
        foreach (var (name, plz, city) in new[]
        {
            ("Alpha GmbH", "20095", "Hamburg"), ("Beta AG", "21073", "Hamburg"),
            ("Gamma KG", "23570", "Lübeck"), ("Delta OHG", "21335", "Lüneburg"),
        })
        {
            await client.PostAsJsonAsync("/api/v1/customers", new
            { displayName = name, city, postalCode = plz, emailConsent = false });
        }

        // Suche nach Ort
        var hh = await client.GetFromJsonAsync<JsonElement>("/api/v1/customers?search=Hamburg");
        Assert.Equal(2, hh.GetProperty("total").GetInt32());

        // Suche nach PLZ-Präfix
        var plz21 = await client.GetFromJsonAsync<JsonElement>("/api/v1/customers?search=21");
        Assert.Equal(2, plz21.GetProperty("total").GetInt32());

        // Pagination: pageSize=2, Seite 1 von 4 gesamt
        var page1 = await client.GetFromJsonAsync<JsonElement>("/api/v1/customers?page=1&pageSize=2");
        Assert.Equal(4, page1.GetProperty("total").GetInt32());
        Assert.Equal(2, page1.GetProperty("items").GetArrayLength());
        Assert.Equal(2, page1.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task RLS_Betrieb_B_sieht_die_Kunden_von_Betrieb_A_nicht()
    {
        var clientA = await RegisterClientAsync();
        var createA = await clientA.PostAsJsonAsync("/api/v1/customers", new
        { displayName = "Nur für A", emailConsent = false });
        var idA = (await createA.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var clientB = await RegisterClientAsync();
        // B sieht A's Kunden weder per Id noch in der Liste
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/v1/customers/{idA}")).StatusCode);
        var listB = await clientB.GetFromJsonAsync<JsonElement>("/api/v1/customers");
        Assert.Equal(0, listB.GetProperty("total").GetInt32());
    }
}
