using System.Net;
using System.Net.Http.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Item 3 (Härtung) — Der Auth-Rate-Limiter partitioniert GEKETTET: großzügig pro
/// Client-IP UND eng pro Konto (E-Mail). Beide Limiter müssen zustimmen. Bewiesen wird
/// hier, dass sich die beiden Partitionen unabhängig auslösen lassen:
///   • Gleiche E-Mail ⇒ das ENGE Konto-Limit (8/min) greift, lange bevor das IP-Limit
///     (30/min) erreicht wäre. So bleibt Passwortraten gegen EIN Konto unpraktikabel.
///   • Viele verschiedene Konten von einer Quelle ⇒ das Konto-Limit greift nie (je
///     Konto nur ein Versuch), aber das GROSSZÜGIGE IP-Limit fängt die Flut
///     (Credential-Stuffing) trotzdem ab.
/// Jede Testmethode bekommt eine frische Factory (frischer Limiter-Zustand), daher
/// stören sich die Fälle nicht.
/// </summary>
public sealed class RateLimitTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private const string Login = "/api/v1/auth/login";

    /// <summary>Konto-Limit (8/min) sperrt EIN Konto, bevor das IP-Limit (30) griffe.</summary>
    [Fact]
    public async Task Gleiche_EMail_wird_nach_dem_engen_Konto_Limit_mit_429_gesperrt()
    {
        var client = Factory.CreateClient();
        var email = $"brute-{Guid.NewGuid():N}@test.de";

        // 8 Fehlversuche gegen dasselbe (unbekannte) Konto ⇒ alle 401 (Permit verbraucht,
        // Endpoint lehnt die Zugangsdaten ab). IP-Eimer steht danach erst bei 8 (< 30).
        for (var i = 0; i < 8; i++)
        {
            var resp = await client.PostAsJsonAsync(Login, new { email, password = "falsch-123456" });
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // Der 9. Versuch auf DASSELBE Konto ⇒ Konto-Limit erschöpft ⇒ 429 (nicht 401):
        // das enge Per-Konto-Limit hat vor dem großzügigen IP-Limit ausgelöst.
        var blocked = await client.PostAsJsonAsync(Login, new { email, password = "falsch-123456" });
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    /// <summary>IP-Limit (30/min) fängt Credential-Stuffing über viele Konten hinweg.</summary>
    [Fact]
    public async Task Viele_verschiedene_Konten_von_einer_Quelle_treffen_das_IP_Limit()
    {
        var client = Factory.CreateClient();

        // 30 Logins gegen JE EIN anderes Konto ⇒ jedes Konto-Limit bleibt bei 1 (nie
        // erschöpft), aber der gemeinsame IP-Eimer füllt sich auf 30. Alle 401.
        for (var i = 0; i < 30; i++)
        {
            var resp = await client.PostAsJsonAsync(Login,
                new { email = $"stuff-{Guid.NewGuid():N}@test.de", password = "falsch-123456" });
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // Der 31. Versuch — wieder ein FRISCHES Konto (Konto-Limit also unbeteiligt) —
        // wird allein vom IP-Limit mit 429 abgewiesen: die Flut aus einer Quelle greift.
        var blocked = await client.PostAsJsonAsync(Login,
            new { email = $"stuff-{Guid.NewGuid():N}@test.de", password = "falsch-123456" });
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }
}
