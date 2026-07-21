using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Stufe-2.2 (Multi-Plattform, ADR-0018) — ADDITIVER App-Transport für Auth.
/// Native Clients senden „X-Auth-Transport: body": der Refresh-Token reist dann im
/// BODY (rein wie raus) statt im HttpOnly-Cookie. Beweist: App bekommt den Token im
/// Body und kann damit rotieren; der Browser-Weg leakt ihn NIE in den Body; die
/// Rotation/Diebstahl-Erkennung greift auf dem App-Weg genauso.
/// </summary>
public sealed class AuthTransportTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private const string Path = "/api/v1/auth";

    private static HttpRequestMessage AppPost(string path, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        req.Headers.Add("X-Auth-Transport", "body");   // App-Signal
        return req;
    }

    [Fact]
    public async Task App_Register_liefert_Refresh_im_Body_und_kann_damit_rotieren()
    {
        var client = Factory.CreateClient();
        var email = $"app-{Guid.NewGuid():N}@test.de";

        // Registrierung als App-Client ⇒ Refresh-Token IM BODY.
        var reg = await client.SendAsync(AppPost($"{Path}/register",
            new { orgName = "App-Betrieb", email, password = "passwort-123456" }));
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);
        var regBody = await reg.Content.ReadFromJsonAsync<JsonElement>();
        var refresh1 = regBody.GetProperty("refreshToken").GetString()!;
        Assert.False(string.IsNullOrEmpty(refresh1));
        Assert.False(string.IsNullOrEmpty(regBody.GetProperty("token").GetString()));
        Assert.True(regBody.TryGetProperty("refreshExpiresAt", out _));

        // Refresh mit dem Body-Token ⇒ neuer Access + ROTIERTER Refresh-Token.
        var r1 = await client.SendAsync(AppPost($"{Path}/refresh", new { refreshToken = refresh1 }));
        Assert.True(r1.StatusCode == HttpStatusCode.OK,
            $"refresh1 body-transport erwartet OK, war {r1.StatusCode}: {await r1.Content.ReadAsStringAsync()}");
        var refresh2 = (await r1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refreshToken").GetString()!;
        Assert.NotEqual(refresh1, refresh2);   // rotiert

        // Der NEUE Token trägt weiter (VOR dem Diebstahl-Test prüfen — s. u.).
        var r2 = await client.SendAsync(AppPost($"{Path}/refresh", new { refreshToken = refresh2 }));
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);

        // Diebstahl-Erkennung (ADR-0007) greift auf dem App-Weg genauso: Das erneute
        // Vorlegen des bereits ROTIERTEN refresh1 ist ein Wiederverwendungs-Signal ⇒
        // 401 (und serverseitig werden ALLE Tokens des Users widerrufen — deshalb
        // steht dieser Schritt bewusst ZULETZT).
        var rReuse = await client.SendAsync(AppPost($"{Path}/refresh", new { refreshToken = refresh1 }));
        Assert.Equal(HttpStatusCode.Unauthorized, rReuse.StatusCode);
    }

    [Fact]
    public async Task Browser_Register_leakt_den_Refresh_NIE_in_den_Body()
    {
        var client = Factory.CreateClient();
        var email = $"web-{Guid.NewGuid():N}@test.de";

        // OHNE Header ⇒ klassischer Browser-Weg: Token im Body, Refresh NUR im Cookie.
        var reg = await client.PostAsJsonAsync($"{Path}/register",
            new { orgName = "Web-Betrieb", email, password = "passwort-123456" });
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);

        var body = await reg.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrEmpty(body.GetProperty("token").GetString()));
        Assert.False(body.TryGetProperty("refreshToken", out _));       // KEIN Refresh im Body
        Assert.Contains(reg.Headers, h => h.Key == "Set-Cookie"
            && h.Value.Any(v => v.StartsWith("wm_refresh=")));           // sondern im HttpOnly-Cookie
    }

    [Fact]
    public async Task App_Refresh_ohne_Body_Token_ist_401()
    {
        var client = Factory.CreateClient();
        // App-Header gesetzt, aber kein Token im Body ⇒ 401 (liest bewusst NUR den
        // Body, nie den Cookie — schließt die XSS-Exfiltration).
        var resp = await client.SendAsync(AppPost($"{Path}/refresh", new { }));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }
}
