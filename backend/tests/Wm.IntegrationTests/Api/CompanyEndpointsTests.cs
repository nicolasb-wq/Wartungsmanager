using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>D1c (ADR-0062) — Betriebsangaben (Absender): GET/PUT admin-only, Trim/Null,
/// E-Mail-Validierung, org-scoped.</summary>
public sealed class CompanyEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    [Fact]
    public async Task Default_leer_dann_setzen_und_wieder_lesen()
    {
        var (client, _) = await RegisterAsync();   // Admin

        // Frisch registriert ⇒ alle Felder null.
        var start = await client.GetFromJsonAsync<JsonElement>("/api/v1/org/company");
        Assert.Equal(JsonValueKind.Null, start.GetProperty("street").ValueKind);
        Assert.Equal(JsonValueKind.Null, start.GetProperty("vatId").ValueKind);

        // Setzen (mit Whitespace, der zu null/Trim normalisiert wird).
        var put = await client.PutAsJsonAsync("/api/v1/org/company", new
        {
            street = "Handwerkerweg 5", postalCode = "20095", city = "Hamburg",
            phone = "040 1234567", email = "info@betrieb.de",
            vatId = "DE123456789", taxNumber = "  ",   // nur Leerzeichen ⇒ null
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Handwerkerweg 5", saved.GetProperty("street").GetString());
        Assert.Equal("info@betrieb.de", saved.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("taxNumber").ValueKind);   // getrimmt ⇒ null

        // Erneut lesen ⇒ persistiert.
        var again = await client.GetFromJsonAsync<JsonElement>("/api/v1/org/company");
        Assert.Equal("20095", again.GetProperty("postalCode").GetString());
        Assert.Equal("DE123456789", again.GetProperty("vatId").GetString());
    }

    [Fact]
    public async Task Ungueltige_Email_ist_422()
    {
        var (client, _) = await RegisterAsync();
        var r = await client.PutAsJsonAsync("/api/v1/org/company", new { email = "kein-at-zeichen" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task Fremde_Org_sieht_die_Angaben_nicht()
    {
        var (clientA, _) = await RegisterAsync();
        await clientA.PutAsJsonAsync("/api/v1/org/company", new { city = "Hamburg" });

        var (clientB, _) = await RegisterAsync();
        var b = await clientB.GetFromJsonAsync<JsonElement>("/api/v1/org/company");
        Assert.Equal(JsonValueKind.Null, b.GetProperty("city").ValueKind);   // strikt org-scoped
    }

    [Fact]
    public async Task Ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/org/company")).StatusCode);
    }
}
