using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// Rollen-Etappe B — die Sicherheitsgrenze des Kundenportals. Beweist: ein Kunden-Login sieht
/// AUSSCHLIESSLICH die Daten seines eigenen Kunden-Datensatzes, nie fremde, und kommt in keinen
/// Büro-/Faktura-/Admin-Bereich. Zusätzlich: das Portal ist nur für die Rolle Kunde da.
/// </summary>
public sealed class PortalIsolationTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomerAsync(Guid orgId, string name)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = name };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private async Task<HttpClient> KundeClientAsync(HttpClient admin, Guid customerId)
    {
        var email = $"kunde-{Guid.NewGuid():N}@test.de";
        const string pw = "kunde-123456";
        var create = await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Portal", role = "kunde", password = pw, customerId });
        create.EnsureSuccessStatusCode();

        var client = Factory.CreateClient();
        var token = (await (await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = pw }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private static async Task<Guid> IssueInvoiceAsync(HttpClient office, Guid customerId, int cents)
    {
        var created = await office.PostAsJsonAsync("/api/v1/invoices", new { customerId });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await office.PutAsJsonAsync($"/api/v1/invoices/{id}", new
        {
            lines = new[] { new { description = "Leistung", quantity = 1, unitPriceCents = cents } },
        });
        await office.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        return id;
    }

    [Fact]
    public async Task Kunde_sieht_nur_den_eigenen_Kontakt()
    {
        var (admin, orgId) = await RegisterAsync();
        var a = await SeedCustomerAsync(orgId, "Kunde Alpha");
        await SeedCustomerAsync(orgId, "Kunde Beta");
        var kunde = await KundeClientAsync(admin, a);

        var me = await (await kunde.GetAsync("/api/v1/portal/me")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Kunde Alpha", me.GetProperty("displayName").GetString());
        Assert.Equal(a, me.GetProperty("customerId").GetGuid());
    }

    [Fact]
    public async Task Kunde_sieht_nur_die_eigenen_Rechnungen()
    {
        var (admin, orgId) = await RegisterAsync();
        var a = await SeedCustomerAsync(orgId, "Kunde Alpha");
        var b = await SeedCustomerAsync(orgId, "Kunde Beta");
        // Zwei Rechnungen für A, eine für B — der Kunde A darf GENAU seine zwei sehen.
        await IssueInvoiceAsync(admin, a, 41100);
        await IssueInvoiceAsync(admin, a, 12000);
        await IssueInvoiceAsync(admin, b, 92700);

        var kunde = await KundeClientAsync(admin, a);
        var inv = await (await kunde.GetAsync("/api/v1/portal/invoices")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, inv.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Kunde_kommt_in_keinen_Buero_Faktura_oder_Admin_Bereich()
    {
        var (admin, orgId) = await RegisterAsync();
        var a = await SeedCustomerAsync(orgId, "Kunde Alpha");
        var kunde = await KundeClientAsync(admin, a);

        Assert.Equal(HttpStatusCode.OK, (await kunde.GetAsync("/api/v1/portal/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await kunde.GetAsync("/api/v1/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await kunde.GetAsync("/api/v1/invoices")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await kunde.GetAsync("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await kunde.GetAsync("/api/v1/tasks")).StatusCode);
    }

    [Fact]
    public async Task Portal_ist_nur_fuer_die_Rolle_Kunde()
    {
        // Das Büro (hier: der Admin) hat KEINEN Portal-Zugang — das Portal gehört den Kunden.
        var admin = await RegisterClientAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/v1/portal/me")).StatusCode);
    }

    [Fact]
    public async Task Kundenzugang_anlegen_verlangt_einen_gueltigen_Kunden()
    {
        var (admin, orgId) = await RegisterAsync();

        // ohne customerId ⇒ 422 (Validierung)
        var ohne = await admin.PostAsJsonAsync("/api/v1/users",
            new { email = $"k-{Guid.NewGuid():N}@test.de", displayName = "K", role = "kunde", password = "kunde-123456" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ohne.StatusCode);

        // fremder/unbekannter Kunde ⇒ 404 (NotFound)
        var fremd = await admin.PostAsJsonAsync("/api/v1/users",
            new { email = $"k-{Guid.NewGuid():N}@test.de", displayName = "K", role = "kunde",
                  password = "kunde-123456", customerId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, fremd.StatusCode);

        // zweiter Zugang zum selben Kunden ⇒ 409 (1 Login = 1 Kunde)
        var a = await SeedCustomerAsync(orgId, "Kunde Alpha");
        await KundeClientAsync(admin, a);
        var doppelt = await admin.PostAsJsonAsync("/api/v1/users",
            new { email = $"k-{Guid.NewGuid():N}@test.de", displayName = "K2", role = "kunde",
                  password = "kunde-123456", customerId = a });
        Assert.Equal(HttpStatusCode.Conflict, doppelt.StatusCode);
    }
}
