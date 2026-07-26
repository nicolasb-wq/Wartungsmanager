using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>A2 (ADR-0069) — Beleg (Angebot/Rechnung) als PDF per E-Mail an die Kundschaft:
/// Testmodus leitet an die Betriebsadresse um; ohne Testmodus geht es an die Kunden-E-Mail;
/// ohne Empfänger ⇒ 422. Der echte SMTP-Weg ist neutralisiert (TestMailTransport), der
/// PDF-Anhang wird echt gerendert.</summary>
public sealed class DocumentEmailTests(PostgresFixture fx) : ApiTestBase(fx)
{

    // Zweitprüfung Etappe 0: Gegenstand dieser Klasse ist die FACHLOGIK (Mahnstufe, Gebühr,
    // offener Betrag, Empfängerwahl) — nicht das Rendern. Ohne Ersatz-Renderer hingen diese
    // Tests an einem echten Chromium und fielen auf dem GitHub-Runner aus (das waren die
    // roten CI-Tests). Das echte Rendern beweisen die PDF-Endpoint-Tests separat.
    protected override bool UseFakePdfRenderer => true;
    private async Task<Guid> SeedCustomer(Guid orgId, string? email)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Kunde", Email = email };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private async Task SetOrg(Guid orgId, string? email, bool testMode)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () => await ctx.Organizations
            .Where(o => o.Id == orgId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Email, email)
                .SetProperty(o => o.ExternalMailTestMode, testMode)));
    }

    private static async Task<Guid> CreateQuote(HttpClient client, Guid customerId)
        => (await (await client.PostAsJsonAsync("/api/v1/quotes", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

    private static async Task<Guid> CreateInvoice(HttpClient client, Guid customerId)
        => (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

    [Fact]
    public async Task Testmodus_leitet_an_die_Betriebsadresse_um_mit_PDF_Anhang()
    {
        var (client, orgId) = await RegisterAsync();
        await SetOrg(orgId, "betrieb@test.de", testMode: true);
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var quoteId = await CreateQuote(client, customerId);

        var marker = $"Angebot-{Guid.NewGuid():N}";
        var resp = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/email",
            new { to = "kunde@test.de", subject = marker, body = "Anbei unser Angebot." });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("testMode").GetBoolean());
        Assert.Equal("betrieb@test.de", body.GetProperty("sentTo").GetString());   // umgeleitet

        var mail = TestMailTransport.Sent.Single(m => m.Subject.Contains(marker));
        Assert.Equal("betrieb@test.de", mail.ToEmail);                 // NICHT an den Kunden
        Assert.StartsWith("[TESTMODUS]", mail.Subject);
        Assert.NotNull(mail.AttachmentBytes);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(mail.AttachmentBytes![..4]));
    }

    [Fact]
    public async Task Ohne_Testmodus_geht_die_Rechnung_an_die_Kunden_Email()
    {
        var (client, orgId) = await RegisterAsync();
        await SetOrg(orgId, "betrieb@test.de", testMode: false);
        var customerId = await SeedCustomer(orgId, "empfaenger@test.de");
        var invId = await CreateInvoice(client, customerId);

        var marker = $"Rechnung-{Guid.NewGuid():N}";
        // Empfänger leer ⇒ hinterlegte Kunden-E-Mail wird verwendet.
        var resp = await client.PostAsJsonAsync($"/api/v1/invoices/{invId}/email",
            new { to = (string?)null, subject = marker, body = "Anbei Ihre Rechnung." });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("testMode").GetBoolean());
        Assert.Equal("empfaenger@test.de", body.GetProperty("sentTo").GetString());

        var mail = TestMailTransport.Sent.Single(m => m.Subject.Contains(marker));
        Assert.Equal("empfaenger@test.de", mail.ToEmail);
        Assert.False(mail.Subject.StartsWith("[TESTMODUS]"));
        Assert.NotNull(mail.AttachmentBytes);
    }

    [Fact]
    public async Task Ohne_Empfaenger_und_ohne_Kunden_Email_ist_422()
    {
        var (client, orgId) = await RegisterAsync();
        await SetOrg(orgId, "betrieb@test.de", testMode: false);
        var customerId = await SeedCustomer(orgId, email: null);   // Kunde ohne E-Mail
        var quoteId = await CreateQuote(client, customerId);

        var resp = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/email",
            new { to = (string?)null, subject = "Betreff", body = "Text" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Leerer_Betreff_ist_422()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var quoteId = await CreateQuote(client, customerId);

        var resp = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/email",
            new { to = "kunde@test.de", subject = "   ", body = "Text" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }
    [Fact]
    public async Task Fremde_Wunschadresse_wird_abgelehnt()
    {
        // Prüfbefund P-17: Die Wunschadresse hatte Vorrang und wurde nirgends geprüft — damit war
        // die Installation als authentifizierter Mail-Relay nutzbar (freier Betreff, freier Text,
        // PDF im Anhang, Versand über SMTP und Absender-Reputation des Betreibers).
        var (client, orgId) = await RegisterAsync();
        await SetOrg(orgId, "betrieb@test.de", testMode: false);
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var quoteId = await CreateQuote(client, customerId);

        var resp = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/email",
            new { to = "opfer@fremde-domain.de", subject = "Ihr Angebot", body = "Guten Tag" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Kunden_und_Betriebsadresse_bleiben_erlaubt()
    {
        // Gegenprobe: Die Prüfung darf den echten Bedarf nicht blockieren — an die Kundschaft
        // senden und sich selbst eine Kopie schicken muss weiter gehen.
        var (client, orgId) = await RegisterAsync();
        await SetOrg(orgId, "betrieb@test.de", testMode: false);
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var quoteId = await CreateQuote(client, customerId);

        var anKunde = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/email",
            new { to = "kunde@test.de", subject = "Ihr Angebot", body = "Guten Tag" });
        Assert.True(anKunde.IsSuccessStatusCode, $"An die Kundenadresse muss gehen (war: {anKunde.StatusCode}).");

        var anBetrieb = await client.PostAsJsonAsync($"/api/v1/quotes/{quoteId}/email",
            new { to = "betrieb@test.de", subject = "Kopie", body = "Zur Ablage" });
        Assert.True(anBetrieb.IsSuccessStatusCode, $"An die Betriebsadresse muss gehen (war: {anBetrieb.StatusCode}).");
    }

}
