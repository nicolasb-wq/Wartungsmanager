using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// TIEFENPRÜFUNG P-02 — Der CSV-Voll-Export des Kundenstamms ist Büro-Arbeit.
///
/// Der Export zieht ALLE nicht gelöschten Kunden ungepaged in einem einzigen Aufruf, inklusive
/// E-Mail, Telefon, Anschrift und Notizen. Der Kunden-IMPORT verlangte schon immer "office" —
/// der Export war versehentlich für jede eingeloggte Rolle offen, also auch für Techniker.
/// Das ist kein Mandantenbruch (RLS greift), aber ein Massen-Abfluss in einem Klick.
///
/// Diese Tests fixieren die Rollengrenze. Vor dem Fix war der erste Test rot (Techniker bekam 200).
/// </summary>
public sealed class KundenExportRechteTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<HttpClient> TechnikerClientAsync(HttpClient admin)
    {
        var email = $"tech-{Guid.NewGuid():N}@test.de";
        const string pw = "techniker-123456";
        await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Techniker", role = "technician", password = pw });

        var tech = Factory.CreateClient();
        var token = (await (await tech.PostAsJsonAsync("/api/v1/auth/login", new { email, password = pw }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        tech.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return tech;
    }

    [Fact]
    public async Task Techniker_darf_den_Kundenstamm_NICHT_als_CSV_exportieren()
    {
        var admin = await RegisterClientAsync();
        var tech = await TechnikerClientAsync(admin);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.GetAsync("/api/v1/customers/export.csv")).StatusCode);
    }

    [Fact]
    public async Task Buero_darf_weiterhin_exportieren_und_bekommt_die_Kundendaten()
    {
        var admin = await RegisterClientAsync();
        await admin.PostAsJsonAsync("/api/v1/customers",
            new { displayName = "Exportkunde", email = "kunde@test.de", phone = "040-123" });

        var resp = await admin.GetAsync("/api/v1/customers/export.csv");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var csv = await resp.Content.ReadAsStringAsync();
        Assert.True(csv.Contains("Exportkunde"), "Der Export muss den angelegten Kunden enthalten.");
        Assert.True(csv.Contains("E-Mail"), "Die Kopfzeile muss die Spaltennamen tragen.");
    }

    [Fact]
    public async Task Techniker_sieht_Kunden_weiterhin_einzeln_ueber_die_Liste()
    {
        // Gegenprobe: Die Rollengrenze betrifft NUR den Massen-Export. Die Feldarbeit
        // (Kundenliste/Kundenakte ansehen) muss für Techniker unverändert funktionieren,
        // sonst hätte der Fix die Anwendung für den Außendienst kaputtgemacht.
        var admin = await RegisterClientAsync();
        await admin.PostAsJsonAsync("/api/v1/customers", new { displayName = "Sichtbarer Kunde" });
        var tech = await TechnikerClientAsync(admin);

        var resp = await tech.GetAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(body.Contains("Sichtbarer Kunde"), "Techniker müssen die Kundenliste weiter lesen dürfen.");
    }
}
