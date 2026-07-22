using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Code-Review-Härtung: Readiness-Probe (DB) und die Reverse-Proxy-Auswertung
/// (ForwardedHeaders). Ohne letztere baute die ICS-Feed-URL hinter Caddy den
/// internen Host ("http://api:8080/...") statt der öffentlichen HTTPS-Adresse.
/// </summary>
public sealed class ProxyAndHealthTests(PostgresFixture fx) : ApiTestBase(fx)
{
    [Fact]
    public async Task Readiness_bestaetigt_die_DB_Verbindung()
    {
        var resp = await Factory.CreateClient().GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("ready",
            (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Feed_URL_folgt_X_Forwarded_Proto_und_Host()
    {
        var client = await RegisterClientAsync();
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me/feed-url");
        req.Headers.Add("X-Forwarded-Proto", "https");
        req.Headers.Add("X-Forwarded-Host", "wartung.example.de");

        var resp = await client.SendAsync(req);
        var url = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        // Öffentliche Adresse statt des internen Compose-Hosts — sonst wäre das Abo unbrauchbar.
        Assert.StartsWith("https://wartung.example.de/feed/", url);
    }
}
