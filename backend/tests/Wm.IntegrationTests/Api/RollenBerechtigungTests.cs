using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Rollen-Etappe A (6 Rollen). Fixiert die feinere Rechtetrennung serverseitig:
///  * Disponent — plant (Tagesgeschäft/office), fakturiert aber NICHT (billing → 403).
///  * Büro und Geschäftsführer — dürfen fakturieren (billing → 200).
///  * „Kunde" ist noch nicht vergebbar (Etappe B): das Anlegen wird abgewiesen.
/// Die reinen Anzeige-Gates im Frontend sind unerheblich — hier zählt der Server.
/// </summary>
public sealed class RollenBerechtigungTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<HttpClient> ClientForRoleAsync(HttpClient admin, string role)
    {
        var email = $"{role}-{Guid.NewGuid():N}@test.de";
        const string pw = "rollen-123456";
        var create = await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = role, role, password = pw });
        create.EnsureSuccessStatusCode();

        var client = Factory.CreateClient();
        var token = (await (await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = pw }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Disponent_darf_planen_aber_nicht_fakturieren()
    {
        var admin = await RegisterClientAsync();
        var dispo = await ClientForRoleAsync(admin, "disponent");

        // Tagesgeschäft (office): Kundenstamm ansehen ist erlaubt.
        Assert.Equal(HttpStatusCode.OK, (await dispo.GetAsync("/api/v1/customers")).StatusCode);
        // Verkauf/Faktura (billing): Rechnungen sind tabu.
        Assert.Equal(HttpStatusCode.Forbidden, (await dispo.GetAsync("/api/v1/invoices")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispo.GetAsync("/api/v1/quotes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispo.GetAsync("/api/v1/contracts")).StatusCode);
    }

    [Fact]
    public async Task Buero_darf_fakturieren()
    {
        var admin = await RegisterClientAsync();
        var buero = await ClientForRoleAsync(admin, "office");

        Assert.Equal(HttpStatusCode.OK, (await buero.GetAsync("/api/v1/invoices")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await buero.GetAsync("/api/v1/customers")).StatusCode);
    }

    [Fact]
    public async Task Geschaeftsfuehrer_darf_fakturieren_und_planen()
    {
        var admin = await RegisterClientAsync();
        var gf = await ClientForRoleAsync(admin, "geschaeftsfuehrer");

        Assert.Equal(HttpStatusCode.OK, (await gf.GetAsync("/api/v1/invoices")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await gf.GetAsync("/api/v1/customers")).StatusCode);
    }

    [Fact]
    public async Task Systemverwaltung_bleibt_nur_dem_Administrator()
    {
        var admin = await RegisterClientAsync();
        var gf = await ClientForRoleAsync(admin, "geschaeftsfuehrer");

        // Benutzerverwaltung (admin-Policy) ist auch für die Geschäftsführung tabu.
        Assert.Equal(HttpStatusCode.Forbidden, (await gf.GetAsync("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/users")).StatusCode);
    }

    [Fact]
    public async Task Rolle_Kunde_verlangt_einen_Kunden()
    {
        // Kunde IST vergebbar (Etappe B), aber nur MIT verknüpftem Kunden. Ohne ⇒ 422.
        // Die vollständige Portal-Isolation prüft PortalIsolationTests.
        var admin = await RegisterClientAsync();
        var resp = await admin.PostAsJsonAsync("/api/v1/users",
            new { email = $"k-{Guid.NewGuid():N}@test.de", displayName = "Kunde", role = "kunde", password = "kunde-123456" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }
}
