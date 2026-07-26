using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ZWEITPRÜFUNG Etappe 0 — Verhalten, wenn die PDF-Erzeugung NICHT verfügbar ist.
///
/// Ursache der sieben roten CI-Tests: Der Renderer warf bei fehlendem Chromium eine nackte
/// <c>InvalidOperationException</c>, die ungefiltert als HTTP 500 „Interner Fehler" beim Büro
/// ankam. Weil der komplette Beleg-Mailweg (Angebot, Rechnung, JEDE Mahnung) am PDF hängt, traf
/// das nicht nur den Download: Mahnungen schlugen fehl, die Mahnstufe blieb stehen, und der
/// Sammel-Mahnlauf brach beim ersten Fehler komplett ab.
///
/// Das ist kein reines Testumgebungs-Thema: Genauso verhält sich die Anwendung, wenn Chromium im
/// Produktionscontainer abstürzt, in ein Speicherlimit läuft oder nach einem fehlerhaften Deploy
/// fehlt. Aus einem 500 kann das Büro nichts ableiten — aus einem 503 mit klarem Text schon.
///
/// Diese Tests erzwingen den Ausfall gezielt über einen ungültigen Chromium-Pfad. Sie laufen
/// deshalb ÜBERALL, auch auf dem GitHub-Runner ohne Browser.
/// </summary>
[Collection("pg")]
public sealed class PdfNichtVerfuegbarTests(PostgresFixture fx) : IAsyncLifetime
{
    private WmApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        // Chromium bewusst ins Leere zeigen lassen ⇒ der Renderer MUSS scheitern.
        _factory = new WmApiFactory(fx.AppConnectionString, null,
            new Wm.Infrastructure.Pdf.PdfRenderOptions { ChromiumPath = "/nicht/vorhanden/chromium" });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<(HttpClient Client, Guid OrgId)> RegisterAsync()
    {
        var client = _factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { orgName = "PDF-Ausfall", email = $"pdf-{Guid.NewGuid():N}@test.de", password = "passwort-123456" });
        resp.EnsureSuccessStatusCode();
        var token = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var orgId = Guid.Parse(new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler()
            .ReadJsonWebToken(token).GetClaim("org").Value);
        return (client, orgId);
    }

    private async Task<Guid> SeedCustomer(Guid orgId)
    {
        await using var ctx = fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Kunde", Email = "kunde@test.de" };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private static async Task<Guid> CreateQuote(HttpClient client, Guid customerId)
        => (await (await client.PostAsJsonAsync("/api/v1/quotes", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

    [Fact]
    public async Task Angebots_PDF_meldet_503_statt_500()
    {
        var (client, orgId) = await RegisterAsync();
        var quoteId = await CreateQuote(client, await SeedCustomer(orgId));

        var resp = await client.GetAsync($"/api/v1/quotes/{quoteId}/pdf");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        var problem = await resp.Content.ReadAsStringAsync();
        Assert.True(problem.Contains("PDF-Erzeugung nicht verfügbar"),
            $"Die Antwort muss den Grund benennen, damit das Büro etwas damit anfangen kann. War: {problem}");
    }

    [Fact]
    public async Task Beleg_Mailversand_meldet_503_statt_500()
    {
        var (client, orgId) = await RegisterAsync();
        var quoteId = await CreateQuote(client, await SeedCustomer(orgId));

        var resp = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/email",
            new { to = "kunde@test.de", subject = "Ihr Angebot", body = "Guten Tag" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
    }

    [Fact]
    public async Task Sammel_Mahnlauf_bricht_NICHT_komplett_ab()
    {
        // Der wichtigste Fall: Vorher riss die erste scheiternde Rechnung den ganzen Lauf ab —
        // der Aufrufer bekam 500, und ALLE weiteren überfälligen Rechnungen blieben ungemahnt.
        // Jetzt muss der Lauf durchlaufen und die Fehlschläge sauber zusammenfassen.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);

        // Zwei überfällige, gestellte Rechnungen anlegen.
        for (var i = 0; i < 2; i++)
        {
            var invId = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
                .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await client.PutAsJsonAsync($"/api/v1/invoices/{invId}", new
            {
                title = "Leistung", notes = (string?)null,
                lines = new[] { new { description = "Arbeit", quantity = 1.0m, unitPriceCents = 10000 } },
            });
            await client.PostAsJsonAsync($"/api/v1/invoices/{invId}/status", new { status = "issued" });
            await using var ctx = fx.CreateContext(new TenantContext { OrganizationId = orgId });
            await TestData.InTx(ctx, async () => await ctx.Invoices.Where(x => x.Id == invId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.DueOn,
                    DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30))));
        }

        var resp = await client.PostAsJsonAsync("/api/v1/invoices/reminders/run", new { });

        Assert.True(resp.IsSuccessStatusCode,
            $"Der Sammellauf muss eine Zusammenfassung liefern statt abzustürzen (war: {resp.StatusCode}).");
        var summary = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, summary.GetProperty("total").GetInt32());
        Assert.Equal(2, summary.GetProperty("failed").GetInt32());   // beide scheitern, keine bricht den Lauf ab
        Assert.Equal(0, summary.GetProperty("sent").GetInt32());
    }
}
