using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wm.Infrastructure.Mail;

namespace Wm.IntegrationTests.Api;

/// <summary>Transport, der wie ein nicht erreichbarer Mailserver scheitert (Z-04).</summary>
file sealed class KaputterMailTransport : IMailTransport
{
    public Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
        => throw new MailUnavailableException("Verbindung zu smtp.example.de:587 abgelehnt");
}

/// <summary>Transport wie der Logging-Fallback: meldet Erfolg, sendet nichts (Z-02).</summary>
file sealed class NurProtokollTransport : IMailTransport
{
    public bool IsRealDelivery => false;
    public Task SendAsync(OutgoingMail mail, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>
/// ZWEITPRÜFUNG Etappe 1 — der Mailweg unter realen Störungen.
///
/// Z-04: Ein nicht erreichbarer Mailserver kam als nacktes 500 „Interner Fehler" heraus (ohne Detail,
/// weil bei 500 bewusst keines nach außen geht). Für das Büro nicht von einem Programmfehler zu
/// unterscheiden — obwohl ein erneuter Versuch genau richtig ist, denn der Mahnstand wird erst NACH
/// erfolgreichem Versand fortgeschrieben. Betroffen war jeder Belegversand und jede Mahnung.
///
/// Z-02: Ohne SMTP schreibt der Logging-Fallback die Mail ins Log und meldet Erfolg. Die Mahnung
/// eskalierte daraufhin die Stufe, buchte die MAHNGEBÜHR und protokollierte „verschickt an kunde@…".
/// In Produktion ist dieser Zustand seit Etappe 1 unmöglich (Startabbruch ohne Mail:Host); wo er
/// erlaubt bleibt, muss das Protokoll ihn benennen statt eine Zustellung zu behaupten.
/// </summary>
public sealed class MailAusfallTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Wie ApiTestBase, aber mit austauschbarem Mail-Transport und Ersatz-PDF-Renderer
    /// (Gegenstand ist der Mailweg, nicht das Rendern — läuft so auch ohne Chromium in der CI).</summary>
    private sealed class Factory<TTransport>(string conn) : WebApplicationFactory<Program>
        where TTransport : class, IMailTransport
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:App"] = conn,
                    ["Auth:JwtSecret"] = "integrationstest-geheimnis-mit-mehr-als-32-zeichen",
                    ["Feed:Secret"] = TestSecrets.FeedSecret,
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IMailTransport>();
                services.AddScoped<IMailTransport, TTransport>();
                services.RemoveAll<Wm.Infrastructure.Pdf.IProtocolPdfRenderer>();
                services.AddSingleton<Wm.Infrastructure.Pdf.IProtocolPdfRenderer, FakePdfRenderer>();
            });
        }
    }

    /// <summary>Registriert einen Betrieb auf der übergebenen Factory und liefert den Client.</summary>
    private static async Task<HttpClient> RegisterAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        var resp = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            orgName = "Mailausfall GmbH", email = $"mail-{Guid.NewGuid():N}@test.de",
            password = "passwort-123456",
        });
        resp.EnsureSuccessStatusCode();
        var token = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    /// <summary>Überfällige, gestellte Rechnung mit Kunden-E-Mail — mahnfähig.</summary>
    private static async Task<Guid> UeberfaelligeRechnungAsync(HttpClient c)
    {
        var kunde = await PostIdAsync(c, "/api/v1/customers",
            new { displayName = "Mahnkunde", email = "mahnkunde@test.de", emailConsent = false });
        var inv = await PostIdAsync(c, "/api/v1/invoices", new { customerId = kunde });
        (await c.PutAsJsonAsync($"/api/v1/invoices/{inv}", new
        {
            title = "Wartung",
            lines = new[] { new { description = "Arbeit", quantity = 1m, unitPriceCents = 20000 } },
        }, Json)).EnsureSuccessStatusCode();
        (await c.PostAsJsonAsync($"/api/v1/invoices/{inv}/status", new { status = "issued" }, Json))
            .EnsureSuccessStatusCode();
        return inv;
    }

    private static async Task<Guid> PostIdAsync(HttpClient c, string url, object body)
    {
        var resp = await c.PostAsJsonAsync(url, body, Json);
        Assert.True(resp.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK,
            $"POST {url} ⇒ {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement
            .GetProperty("id").GetGuid();
    }

    /// <summary>Fälligkeit in die Vergangenheit ziehen (Roh-SQL, umgeht RLS bewusst).</summary>
    private async Task UeberfaelligMachen(Guid invoiceId)
    {
        await using var conn = new Npgsql.NpgsqlConnection(Fx.AdminConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "UPDATE invoice SET due_on = current_date - 30 WHERE id = @i", conn);
        cmd.Parameters.AddWithValue("i", invoiceId);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Belegversand_bei_Mailserver_Ausfall_ergibt_503_mit_Erklaerung()
    {
        await using var factory = new Factory<KaputterMailTransport>(Fx.AppConnectionString);
        var c = await RegisterAsync(factory);
        var inv = await UeberfaelligeRechnungAsync(c);

        var resp = await c.PostAsJsonAsync($"/api/v1/invoices/{inv}/email",
            new { to = (string?)null, subject = "Ihre Rechnung", body = "Anbei die Rechnung." }, Json);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.Contains("E-Mail-Versand nicht verfügbar", text);
    }

    [Fact]
    public async Task Mahnung_bei_Mailserver_Ausfall_ergibt_503_und_laesst_den_Mahnstand_unberuehrt()
    {
        // Der wichtige Teil: KEINE Gebühr, KEINE Stufe, KEIN Mahndatum — sonst wäre die Rechnung
        // nach einem SMTP-Ausfall „gemahnt", ohne dass ein Brief existiert, und die Kadenzsperre
        // (7 Tage) verhinderte eine Woche lang den nächsten Versuch.
        await using var factory = new Factory<KaputterMailTransport>(Fx.AppConnectionString);
        var c = await RegisterAsync(factory);
        var inv = await UeberfaelligeRechnungAsync(c);
        await UeberfaelligMachen(inv);

        var resp = await c.PostAsJsonAsync($"/api/v1/invoices/{inv}/reminder",
            new { to = (string?)null, subject = "Zahlungserinnerung", body = "Bitte zahlen." }, Json);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        Assert.Equal(0, await Fx.RawScalar("SELECT reminder_level FROM invoice WHERE id = @i", ("i", inv)));
        Assert.Equal(0, await Fx.RawScalar("SELECT reminder_fee_cents FROM invoice WHERE id = @i", ("i", inv)));
        Assert.Equal(DBNull.Value, await Fx.RawScalar(
            "SELECT last_reminded_on FROM invoice WHERE id = @i", ("i", inv)));
    }

    [Fact]
    public async Task Sammel_Mahnung_meldet_Fehlschlaege_statt_stiller_Null()
    {
        // Z-03: Seit dem Etappe-0-Fix isoliert der Sammellauf pro Rechnung — ein Totalausfall endet
        // also in HTTP 200. Dann MUSS failed die Wahrheit sagen, sonst liest sich der Lauf als Erfolg.
        await using var factory = new Factory<KaputterMailTransport>(Fx.AppConnectionString);
        var c = await RegisterAsync(factory);
        foreach (var _ in Enumerable.Range(0, 2))
            await UeberfaelligMachen(await UeberfaelligeRechnungAsync(c));

        var resp = await c.PostAsJsonAsync("/api/v1/invoices/reminders/run", new { }, Json);
        resp.EnsureSuccessStatusCode();
        var s = await resp.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(2, s.GetProperty("total").GetInt32());
        Assert.Equal(0, s.GetProperty("sent").GetInt32());
        Assert.Equal(2, s.GetProperty("failed").GetInt32());

        // Und im Protokoll steht die Zahl ebenfalls — vorher fehlte sie im Audit-Text.
        var audit = await c.GetFromJsonAsync<JsonElement>("/api/v1/audit?page=1&pageSize=20");
        var eintrag = audit.GetProperty("items").EnumerateArray()
            .First(e => e.GetProperty("action").GetString() == "invoice.reminders_run");
        Assert.Contains("2 fehlgeschlagen", eintrag.GetProperty("summary").GetString()!);
    }

    [Fact]
    public async Task Ohne_echten_Versand_vermerkt_das_Protokoll_dass_nur_geloggt_wurde()
    {
        // Z-02: Der Logging-Fallback meldet Erfolg. Das Protokoll darf daraus keine Zustellung machen.
        await using var factory = new Factory<NurProtokollTransport>(Fx.AppConnectionString);
        var c = await RegisterAsync(factory);
        var inv = await UeberfaelligeRechnungAsync(c);

        (await c.PostAsJsonAsync($"/api/v1/invoices/{inv}/email",
            new { to = (string?)null, subject = "Ihre Rechnung", body = "Anbei." }, Json))
            .EnsureSuccessStatusCode();

        var audit = await c.GetFromJsonAsync<JsonElement>("/api/v1/audit?page=1&pageSize=20");
        var eintrag = audit.GetProperty("items").EnumerateArray()
            .First(e => e.GetProperty("action").GetString() == "invoice.emailed");
        Assert.Contains("nur protokolliert", eintrag.GetProperty("summary").GetString()!);
    }

    [Fact]
    public async Task Echter_Versand_traegt_keinen_Nur_protokolliert_Vermerk()
    {
        // Gegenprobe: der Vermerk darf nicht pauschal dranhängen, sonst ist er wertlos.
        await using var factory = new Factory<TestMailTransport>(Fx.AppConnectionString);
        var c = await RegisterAsync(factory);
        var inv = await UeberfaelligeRechnungAsync(c);

        (await c.PostAsJsonAsync($"/api/v1/invoices/{inv}/email",
            new { to = (string?)null, subject = "Ihre Rechnung", body = "Anbei." }, Json))
            .EnsureSuccessStatusCode();

        var audit = await c.GetFromJsonAsync<JsonElement>("/api/v1/audit?page=1&pageSize=20");
        var eintrag = audit.GetProperty("items").EnumerateArray()
            .First(e => e.GetProperty("action").GetString() == "invoice.emailed");
        Assert.DoesNotContain("nur protokolliert", eintrag.GetProperty("summary").GetString()!);
    }
}
