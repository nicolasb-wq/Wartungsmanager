using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Wm.Api.Common;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Stufe-1 (Multi-Plattform) — API-Versionierung: die API lebt unter /api/v1,
/// /api/version ist der unversionierte Handshake, und ein Min-Client-Gate kann zu
/// alte Apps mit 426 abweisen. Der frühere /api-Übergangs-Alias ist ENTFERNT.
/// </summary>
public sealed class ApiVersioningTests(PostgresFixture fx) : ApiTestBase(fx)
{
    // ---- Reine Vergleichslogik (numerisch, NICHT lexikalisch) ----
    [Fact]
    public void ClientVersion_vergleicht_numerisch_und_faellt_offen_zurueck()
    {
        Assert.True(ClientVersion.IsBelow("0.9.0", "1.0.0"));
        Assert.True(ClientVersion.IsBelow("1.9.0", "1.10.0"));   // 9 < 10 numerisch, nicht "9" > "10"
        Assert.True(ClientVersion.IsBelow("1.0", "1.0.1"));
        Assert.False(ClientVersion.IsBelow("1.0.0", "1.0.0"));   // gleich ⇒ nicht darunter
        Assert.False(ClientVersion.IsBelow("2.0.0", "1.0.0"));
        Assert.False(ClientVersion.IsBelow("1.0.0", "0.0.0"));   // Default-Floor sperrt nie
        // Fail-open: kaputte/leere Eingaben blockieren nicht.
        Assert.False(ClientVersion.IsBelow("", "1.0.0"));
        Assert.False(ClientVersion.IsBelow("kaputt", "1.0.0"));
        Assert.False(ClientVersion.IsBelow("1.0.0", null));
    }

    [Fact]
    public async Task Version_Endpunkt_ist_anonym_und_nennt_v1_plus_Floor()
    {
        var resp = await Factory.CreateClient().GetAsync("/api/version");   // ohne Token
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("v1", body.GetProperty("api").GetString());
        Assert.Equal("0.0.0", body.GetProperty("minClient").GetString());
        // §15/§42 Deployment-Identität: OHNE diese Felder liesse sich beim Blue-Green-
        // Wechsel nicht feststellen, WELCHER Stand gerade bedient — `docker ps` zeigt nur,
        // DASS etwas läuft. deploy/rollout.sh prüft damit nach dem Umschalten nach.
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("build").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("instance").GetString()));
        Assert.True(body.GetProperty("startedAt").GetDateTimeOffset() <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Nur_v1_erreichbar_Alt_Alias_ist_entfernt()
    {
        var client = await RegisterClientAsync();
        // Kanonisch /api/v1 funktioniert …
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/customers")).StatusCode);
        // … der frühere unversionierte Übergangs-Alias /api/* ist entfernt ⇒ 404.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/customers")).StatusCode);
    }

    [Fact]
    public async Task Zu_alter_Client_bekommt_426_zu_neuer_kommt_durch()
    {
        // Eigene Factory mit gesetztem Floor 2.0.0.
        using var factory = Factory.WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Client:MinVersion"] = "2.0.0",
                })));
        var client = factory.CreateClient();

        // Zu alt ⇒ 426, BEVOR Auth greift (kein Token nötig).
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/customers");
        req.Headers.Add("X-Client-Version", "1.5.0");
        Assert.Equal(HttpStatusCode.UpgradeRequired, (await client.SendAsync(req)).StatusCode);

        // /api/version bleibt trotzdem erreichbar (sonst wüsste die App nie warum).
        var vreq = new HttpRequestMessage(HttpMethod.Get, "/api/version");
        vreq.Headers.Add("X-Client-Version", "1.5.0");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(vreq)).StatusCode);

        // Aktuell genug ⇒ Gate lässt durch (ohne Token dann 401, NICHT 426).
        var ok = new HttpRequestMessage(HttpMethod.Get, "/api/v1/customers");
        ok.Headers.Add("X-Client-Version", "2.0.0");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(ok)).StatusCode);
    }
}
