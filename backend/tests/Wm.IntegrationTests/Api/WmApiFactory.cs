using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Wm.Infrastructure.Mail;

namespace Wm.IntegrationTests.Api;

/// <summary>Feste Test-Geheimnisse für reproduzierbare Tokens (Feed/Reschedule).</summary>
public static class TestSecrets
{
    public const string FeedSecret = "integrationstest-feed-secret-mit-mehr-als-32-zeichen";
}

/// <summary>Test-Transport: kein SMTP-Netz. Zählt Zustellungen (prozessweit) und merkt sich
/// die versandten Mails (inkl. Anhang), damit Tests Empfänger/Betreff/PDF prüfen können.</summary>
public sealed class TestMailTransport : IMailTransport
{
    private static int _count;
    public static int Count => _count;
    public static readonly System.Collections.Concurrent.ConcurrentQueue<OutgoingMail> Sent = new();
    public Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _count);
        Sent.Enqueue(mail);
        return Task.CompletedTask;
    }
}

/// <summary>
/// B6 — Hostet die echte Wm.Api-Pipeline (Auth, Middleware, RLS, EF) gegen die
/// bereits migrierte Fixture-DB. Environment=Development, damit der Refresh-
/// Cookie über den http-TestServer fließt (Secure würde ihn sonst verwerfen);
/// festes JwtSecret für reproduzierbare Tokens.
/// </summary>
public sealed class WmApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:App"] = connectionString,
                ["Auth:JwtSecret"] = "integrationstest-geheimnis-mit-mehr-als-32-zeichen",
                // Festes Feed-Secret ⇒ reproduzierbare Feed-/Reschedule-Tokens im Test
                // (sonst würfelt Program.cs im Dev einen zufälligen Wert).
                ["Feed:Secret"] = TestSecrets.FeedSecret,
            }));
        // Mail hart neutralisieren: appsettings.Development zeigt auf Mailpit
        // (localhost:1025) — im Test gibt es keinen SMTP-Server. Statt am Config-
        // Timing zu drehen, ersetzen wir den Transport direkt (kein Netz). Der echte
        // SMTP-Weg ist separat in SmtpMailTransportTests bewiesen.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMailTransport>();
            services.AddScoped<IMailTransport, TestMailTransport>();
        });
    }
}

/// <summary>
/// Basis für HTTP-Integrationstests: hält eine Factory pro Testklasse (gegen die
/// geteilte pg-Fixture-DB) und registriert auf Wunsch einen authentifizierten
/// Client (echter /auth/register-Flow ⇒ eigene Org, gültiger Bearer-Token).
/// </summary>
[Collection("pg")]
public abstract class ApiTestBase(PostgresFixture fx) : IAsyncLifetime
{
    protected PostgresFixture Fx { get; } = fx;
    protected WmApiFactory Factory { get; private set; } = null!;

    public Task InitializeAsync()
    {
        Factory = new WmApiFactory(Fx.AppConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await Factory.DisposeAsync();

    /// <summary>Registriert einen frischen Betrieb und liefert einen Client mit Bearer-Token.</summary>
    protected async Task<HttpClient> RegisterClientAsync(string? email = null)
        => (await RegisterAsync(email)).Client;

    /// <summary>Wie RegisterClientAsync, liefert zusätzlich die Org-Id (aus dem JWT)
    /// — für Tests, die Daten direkt per EF in dieselbe Org seeden.</summary>
    protected async Task<(HttpClient Client, Guid OrgId)> RegisterAsync(string? email = null)
    {
        var client = Factory.CreateClient();
        email ??= $"api-{Guid.NewGuid():N}@test.de";
        var resp = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { orgName = "API-Testbetrieb", email, password = "passwort-123456" });
        resp.EnsureSuccessStatusCode();
        var token = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var orgId = Guid.Parse(
            new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler()
                .ReadJsonWebToken(token).GetClaim("org").Value);
        return (client, orgId);
    }
}
