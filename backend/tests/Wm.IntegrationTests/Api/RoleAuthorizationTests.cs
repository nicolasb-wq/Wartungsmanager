using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ADR-0014 — Rollen-Autorisierung der Mutations-Endpunkte. Drei Ebenen:
///   admin   — Benutzer/Org/Audit (bereits in UserEndpointsTests/OrgSettings abgedeckt),
///   office  — CRM-Schreiben, Pläne, Bulk-Terminierung, CSV-Import, Verkaufschancen,
///   (alle)  — Feldarbeit: Aufgabenstatus, Protokolle.
/// Beweist: ein Techniker-Token wird auf Büro-Mutationen mit 403 abgewiesen, darf
/// aber lesen und Feldarbeit tun; ein Office-Token darf die Büro-Mutationen.
/// </summary>
public sealed class RoleAuthorizationTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static object NewCustomer() => new
    {
        displayName = "Rollentest GmbH", email = "info@rollentest.de", phone = "040-1",
        street = "Weg 1", postalCode = "20095", city = "Hamburg", emailConsent = false,
    };

    /// <summary>Legt (als Admin) einen Nutzer mit Rolle an und liefert dessen eingeloggten Client.</summary>
    private async Task<HttpClient> ClientForRoleAsync(HttpClient admin, string role)
    {
        var email = $"{role}-{Guid.NewGuid():N}@test.de";
        var created = await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = $"{role} Nutzer", role, password = "geheim-123456" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var client = Factory.CreateClient();
        var token = (await (await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = "geheim-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Techniker_wird_auf_Buero_Mutationen_mit_403_abgewiesen()
    {
        var admin = await RegisterClientAsync();
        var tech = await ClientForRoleAsync(admin, "technician");

        // CRM-Schreiben
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PostAsJsonAsync("/api/v1/customers", NewCustomer())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PutAsJsonAsync($"/api/v1/customers/{Guid.NewGuid()}", NewCustomer())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.DeleteAsync($"/api/v1/customers/{Guid.NewGuid()}")).StatusCode);
        // Bulk-Terminierung / -Zuweisung
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PostAsJsonAsync("/api/v1/tasks/bulk-assign",
                new { taskIds = new[] { Guid.NewGuid() }, technicianId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PostAsJsonAsync("/api/v1/tasks/bulk-schedule", new { items = Array.Empty<object>() })).StatusCode);
        // Verkaufschancen-Status
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PostAsJsonAsync($"/api/v1/defects/{Guid.NewGuid()}/status", new { target = "won" })).StatusCode);
        // Objektregister (Gebäude/Adresse) bleibt Büro
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PutAsJsonAsync($"/api/v1/properties/{Guid.NewGuid()}",
                new { label = "Objekt" })).StatusCode);
        // Planpflege (Erinnerungs-Kadenz) bleibt Büro
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PutAsJsonAsync($"/api/v1/assets/{Guid.NewGuid()}/plan",
                new { intervalMonths = 12 })).StatusCode);
    }

    [Fact]
    public async Task Techniker_darf_lesen_und_Feldarbeit_tun()
    {
        var admin = await RegisterClientAsync();
        var tech = await ClientForRoleAsync(admin, "technician");

        // Lesen bleibt erlaubt (Techniker braucht Kunden-/Anlagensicht).
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync("/api/v1/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync("/api/v1/tasks")).StatusCode);

        // Feldarbeit: Aufgabenstatus ist NICHT büro-gesperrt. Ohne existierende
        // Aufgabe kommt 404 (Domäne) — entscheidend: es ist KEIN 403 (Authz passiert).
        var status = await tech.PostAsJsonAsync($"/api/v1/tasks/{Guid.NewGuid()}/status",
            new { target = "scheduled" });
        Assert.NotEqual(HttpStatusCode.Forbidden, status.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, status.StatusCode);

        // Anlagen-Stammdaten im Feld (ADR-0014, „Feld darf"): Anlage/Raum anlegen +
        // Anlage korrigieren sind Feldarbeit — KEIN 403 (fehlendes Objekt ⇒ 404).
        Assert.NotEqual(HttpStatusCode.Forbidden,
            (await tech.PutAsJsonAsync($"/api/v1/assets/{Guid.NewGuid()}", new { label = "Kessel" })).StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden,
            (await tech.PostAsJsonAsync($"/api/v1/properties/{Guid.NewGuid()}/assets",
                new { label = "Kessel" })).StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden,
            (await tech.PostAsJsonAsync($"/api/v1/properties/{Guid.NewGuid()}/rooms",
                new { name = "Heizungskeller" })).StatusCode);
    }

    [Fact]
    public async Task Office_darf_die_Buero_Mutationen()
    {
        var admin = await RegisterClientAsync();
        var office = await ClientForRoleAsync(admin, "office");

        // CRM-Schreiben gelingt (201) — Office ist die Dispo/Büro-Rolle.
        var create = await office.PostAsJsonAsync("/api/v1/customers", NewCustomer());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        // Bulk-Assign: kein 403 (Authz passiert). Leere Auswahl ⇒ 422 aus dem Handler.
        var bulk = await office.PostAsJsonAsync("/api/v1/tasks/bulk-assign",
            new { taskIds = Array.Empty<Guid>(), technicianId = Guid.NewGuid() });
        Assert.NotEqual(HttpStatusCode.Forbidden, bulk.StatusCode);
    }
}
