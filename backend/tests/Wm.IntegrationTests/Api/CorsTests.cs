using System.Net.Http;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Security-Review (Auth) — CORS für die native App. Nur die festen Capacitor-
/// Herkünfte (https://localhost / capacitor://localhost) dürfen cross-origin auf
/// die API; eine fremde Herkunft bekommt KEIN Access-Control-Allow-Origin. BEWUSST
/// ohne Credentials — der Cookie-Weg des Browsers wird dadurch nicht geöffnet.
/// </summary>
public sealed class CorsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static HttpRequestMessage Preflight(string origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/api/v1/customers");
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "GET");
        return req;
    }

    [Fact]
    public async Task Capacitor_Herkunft_wird_erlaubt()
    {
        var resp = await Factory.CreateClient().SendAsync(Preflight("https://localhost"));
        Assert.True(resp.Headers.TryGetValues("Access-Control-Allow-Origin", out var vals));
        Assert.Contains("https://localhost", vals!);
        // Kein Credentials-Header ⇒ keine Cookie-basierte Cross-Origin-Sitzung.
        Assert.False(resp.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task Fremde_Herkunft_bekommt_kein_Allow_Origin()
    {
        var resp = await Factory.CreateClient().SendAsync(Preflight("https://evil.example"));
        Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
