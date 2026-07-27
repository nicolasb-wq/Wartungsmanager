using System.Net;
using System.Net.Http.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>FE-L15 — Client-Fehler-Telemetrie: anonym erreichbar, best-effort, kein Body zurück.</summary>
public sealed class ClientErrorsEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{
    [Fact]
    public async Task Anonymer_Client_darf_einen_Render_Fehler_melden()
    {
        // Bewusst OHNE Auth-Header: der ErrorBoundary kann vor dem Login feuern.
        var anon = Factory.CreateClient();
        var res = await anon.PostAsJsonAsync("/api/v1/client-errors", new
        {
            message = "TypeError: cannot read properties of undefined",
            stack = "at Foo (Foo.tsx:12)",
            componentStack = "in Foo\n in App",
            url = "https://app.example.com/aufgaben",
            appVersion = "1.2.3",
        });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
    }

    [Fact]
    public async Task Leerer_Body_ist_ebenfalls_ok()
    {
        var anon = Factory.CreateClient();
        var res = await anon.PostAsJsonAsync("/api/v1/client-errors", new { });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
    }
}
