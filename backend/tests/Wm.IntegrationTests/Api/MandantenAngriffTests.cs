using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ZWEITPRÜFUNG Etappe 1 — gezielter Angriff auf die Mandantengrenze über die SCHREIBWEGE.
///
/// Die erste Prüfung hat die LESEWEGE abgeklopft (fremde Id im Pfad ⇒ 404, Listen/Exporte strikt
/// org-gescopet). Diese Datei greift die andere Richtung an: Kann Betrieb A eine Zeile anlegen, die
/// auf eine Zeile von Betrieb B ZEIGT? Das ist keine akademische Frage — kein einziger der 60
/// Fremdschlüssel im Schema ist zusammengesetzt (es gibt nirgends FOREIGN KEY (organization_id, …)),
/// und die FK-Prüfung führt PostgreSQL als Tabellen-Eigentümer aus, also UNTER Umgehung von RLS.
/// Die Mandantengrenze auf Schreibwegen hängt damit AUSSCHLIESSLICH daran, dass jeder Endpunkt
/// jede aus dem Request stammende Fremd-Id vorher gegen die eigene Org auflöst.
///
/// Jeder Test registriert zwei echte Betriebe über /auth/register (eigene Orgs, eigene Tokens),
/// lässt B echte Daten anlegen und schickt deren Ids dann als A ins Feuer.
/// Erwartung überall: fachliche Ablehnung (404/422) — niemals 2xx und niemals 500.
/// </summary>
public sealed class MandantenAngriffTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Zwei fertig eingerichtete Betriebe: Angreifer A und Opfer B (mit vollem Datengraph).</summary>
    private async Task<(HttpClient A, Guid OrgA, HttpClient B, Opfer Ziel)> ZweiBetriebeAsync()
    {
        var (a, orgA) = await RegisterAsync();
        var (b, _) = await RegisterAsync();
        return (a, orgA, b, await OpferDatenAsync(b));
    }

    /// <summary>Die Ids, mit denen der Angreifer arbeitet — alle über die echte API von B erzeugt.</summary>
    private sealed record Opfer(
        Guid CustomerId, Guid PropertyId, Guid RoomId, Guid AssetId, Guid MaterialId,
        Guid QuoteId, Guid InvoiceId, Guid ContractId, Guid TechnicianId);

    private static async Task<Opfer> OpferDatenAsync(HttpClient b)
    {
        var customer = await CreatedIdAsync(b, "/api/v1/customers",
            new { displayName = "Opfer GmbH", email = "opfer@test.de", emailConsent = false });
        var property = await CreatedIdAsync(b, $"/api/v1/customers/{customer}/properties",
            new { label = "Opfer-Objekt", street = "Weg 1", postalCode = "12345", city = "Ort" });
        var room = await CreatedIdAsync(b, $"/api/v1/properties/{property}/rooms", new { name = "Opfer-Keller" });
        var asset = await CreatedIdAsync(b, $"/api/v1/properties/{property}/assets",
            new { roomId = room, label = "Opfer-Therme" });
        var material = await CreatedIdAsync(b, "/api/v1/materials",
            new { name = "Opfer-Dichtung", unit = "Stk", minStock = 0m, purchasePriceCents = 100, salePriceCents = 200, active = true });
        var quote = await CreatedIdAsync(b, "/api/v1/quotes", new { customerId = customer });
        var invoice = await CreatedIdAsync(b, "/api/v1/invoices", new { customerId = customer });
        var contract = await CreatedIdAsync(b, "/api/v1/contracts", new
        {
            customerId = customer, title = "Opfer-Vertrag", termMonths = 12, priceCents = 12000,
            discountPercent = 0, priceIndexPercent = 0, billingInterval = "yearly",
            autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 90,
        });

        // Techniker von B — Zielobjekt für die Zuweisungs-/Terminierungswege.
        var tech = await CreatedIdAsync(b, "/api/v1/users", new
        {
            email = $"opfer-tech-{Guid.NewGuid():N}@test.de", displayName = "Opfer-Techniker",
            role = "technician", password = "passwort-123456", weeklyCapacity = (int?)null,
        });

        return new Opfer(customer, property, room, asset, material, quote, invoice, contract, tech);
    }

    private static async Task<Guid> CreatedIdAsync(HttpClient c, string url, object body)
    {
        var resp = await c.PostAsJsonAsync(url, body, Json);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK,
            $"Aufbau der Opferdaten fehlgeschlagen: POST {url} ⇒ {(int)resp.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Kernzusicherung dieser Datei: der Angriff wird fachlich abgelehnt. 404 (gibt es für dich nicht)
    /// und 422 (unzulässiger Wert) sind beide richtig — 2xx bedeutet eine mandantenübergreifende
    /// Referenz, und 500 bedeutet, dass die Ablehnung nur zufällig durch einen DB-Fehler passiert
    /// (dann ist derselbe Weg mit einer FREI ERFUNDENEN Id ein Serverfehler statt einer Eingabeprüfung).
    /// </summary>
    private static async Task AbgelehntAsync(HttpResponseMessage resp, string weg)
    {
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(
            resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity
                or HttpStatusCode.Conflict or HttpStatusCode.BadRequest,
            $"{weg}: erwartet 404/422, bekommen {(int)resp.StatusCode}. Antwort: {text}");
    }

    // ---------- Kunde als Wurzel: Angebot, Rechnung, Vertrag, Objekt ----------

    [Fact]
    public async Task Rechnung_auf_fremden_Kunden_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync("/api/v1/invoices", new { customerId = ziel.CustomerId }, Json);
        await AbgelehntAsync(resp, "POST /invoices mit fremdem customerId");

        // Und wirklich keine Zeile: die Roh-Prüfung umgeht RLS und sieht alles.
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM invoice WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Angebot_auf_fremden_Kunden_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync("/api/v1/quotes", new { customerId = ziel.CustomerId }, Json);
        await AbgelehntAsync(resp, "POST /quotes mit fremdem customerId");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM quote WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Vertrag_auf_fremden_Kunden_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId = ziel.CustomerId, title = "Angriff", termMonths = 12, priceCents = 1000,
            discountPercent = 0, priceIndexPercent = 0, billingInterval = "yearly",
            autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 90,
        }, Json);
        await AbgelehntAsync(resp, "POST /contracts mit fremdem customerId");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM service_contract WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Rechnung_aus_fremdem_Angebot_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync("/api/v1/invoices", new { sourceQuoteId = ziel.QuoteId }, Json);
        await AbgelehntAsync(resp, "POST /invoices mit fremdem sourceQuoteId");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM invoice WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Objekt_unter_fremdem_Kunden_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync($"/api/v1/customers/{ziel.CustomerId}/properties",
            new { label = "Angriffs-Objekt", postalCode = "12345" }, Json);
        await AbgelehntAsync(resp, "POST /customers/{fremd}/properties");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM property WHERE organization_id = @o", ("o", orgA)));
    }

    // ---------- Objekt/Raum/Anlage als Wurzel ----------

    [Fact]
    public async Task Raum_unter_fremdem_Objekt_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync($"/api/v1/properties/{ziel.PropertyId}/rooms",
            new { name = "Angriffs-Raum" }, Json);
        await AbgelehntAsync(resp, "POST /properties/{fremd}/rooms");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM room WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Anlage_unter_fremdem_Objekt_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync($"/api/v1/properties/{ziel.PropertyId}/assets",
            new { label = "Angriffs-Anlage" }, Json);
        await AbgelehntAsync(resp, "POST /properties/{fremd}/assets");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM asset WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Anlage_im_eigenen_Objekt_mit_fremdem_Raum_wird_abgelehnt()
    {
        // Der heikelste Fall: das Objekt gehört A (die Prüfung greift), aber die roomId im Rumpf
        // zeigt auf einen Raum von B. Ohne Prüfung der roomId entsteht eine Anlage in A, die auf
        // einen Raum in B verweist — der FK erlaubt es, weil er nur room(id) prüft und RLS bei der
        // FK-Prüfung nicht gilt.
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();
        var kunde = await CreatedIdAsync(a, "/api/v1/customers", new { displayName = "A-Kunde", emailConsent = false });
        var objekt = await CreatedIdAsync(a, $"/api/v1/customers/{kunde}/properties",
            new { label = "A-Objekt", postalCode = "12345" });

        var resp = await a.PostAsJsonAsync($"/api/v1/properties/{objekt}/assets",
            new { roomId = ziel.RoomId, label = "Anlage mit fremdem Raum" }, Json);
        await AbgelehntAsync(resp, "POST /properties/{eigen}/assets mit fremder roomId");

        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM asset a JOIN room r ON r.id = a.room_id "
            + "WHERE a.organization_id = @o AND r.organization_id <> @o", ("o", orgA)));
    }

    [Fact]
    public async Task Eigene_Anlage_auf_fremden_Raum_umhaengen_wird_abgelehnt()
    {
        // Gleicher Angriff über den Änderungsweg (PUT /assets/{id}).
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();
        var kunde = await CreatedIdAsync(a, "/api/v1/customers", new { displayName = "A-Kunde", emailConsent = false });
        var objekt = await CreatedIdAsync(a, $"/api/v1/customers/{kunde}/properties",
            new { label = "A-Objekt", postalCode = "12345" });
        var anlage = await CreatedIdAsync(a, $"/api/v1/properties/{objekt}/assets", new { label = "A-Anlage" });

        var resp = await a.PutAsJsonAsync($"/api/v1/assets/{anlage}",
            new { roomId = ziel.RoomId, label = "A-Anlage" }, Json);
        await AbgelehntAsync(resp, "PUT /assets/{eigen} mit fremder roomId");

        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM asset a JOIN room r ON r.id = a.room_id "
            + "WHERE a.organization_id = @o AND r.organization_id <> @o", ("o", orgA)));
    }

    [Fact]
    public async Task Wartungsplan_fuer_fremde_Anlage_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PutAsJsonAsync($"/api/v1/assets/{ziel.AssetId}/plan",
            new { intervalMonths = 12, preferredMonth = (int?)null, lastCompletedOn = (DateOnly?)null }, Json);
        await AbgelehntAsync(resp, "PUT /assets/{fremd}/plan");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM maintenance_plan WHERE organization_id = @o", ("o", orgA)));
    }

    // ---------- Material als Wurzel ----------

    [Fact]
    public async Task Bestandsbewegung_auf_fremdes_Material_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync($"/api/v1/materials/{ziel.MaterialId}/movements",
            new { delta = -1m, reason = "consumption", note = "Angriff" }, Json);
        await AbgelehntAsync(resp, "POST /materials/{fremd}/movements");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM material_movement WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Rechnungsposition_mit_fremdem_Material_wird_abgelehnt()
    {
        // Positionen tragen optional sourceMaterialId — beim Stellen der Rechnung wird darauf ein
        // Lagerabgang gebucht. Eine fremde materialId darf hier nicht ankommen.
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();
        var kunde = await CreatedIdAsync(a, "/api/v1/customers", new { displayName = "A-Kunde", emailConsent = false });
        var rechnung = await CreatedIdAsync(a, "/api/v1/invoices", new { customerId = kunde });

        var resp = await a.PutAsJsonAsync($"/api/v1/invoices/{rechnung}", new
        {
            title = "Angriff",
            lines = new[]
            {
                new { description = "Fremdes Material", quantity = 1m, unitPriceCents = 100, sourceMaterialId = ziel.MaterialId },
            },
        }, Json);
        await AbgelehntAsync(resp, "PUT /invoices/{eigen} mit fremder sourceMaterialId");

        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM invoice_line l JOIN material m ON m.id = l.source_material_id "
            + "WHERE l.organization_id = @o AND m.organization_id <> @o", ("o", orgA)));
    }

    // ---------- Rechnung/Vertrag als Wurzel ----------

    [Fact]
    public async Task Zahlung_auf_fremde_Rechnung_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync($"/api/v1/invoices/{ziel.InvoiceId}/payments",
            new { amountCents = 1000, paidOn = (DateOnly?)null, note = "Angriff" }, Json);
        await AbgelehntAsync(resp, "POST /invoices/{fremd}/payments");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM invoice_payment WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Vertragsabdeckung_mit_fremder_Anlage_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();
        var kunde = await CreatedIdAsync(a, "/api/v1/customers", new { displayName = "A-Kunde", emailConsent = false });
        var vertrag = await CreatedIdAsync(a, "/api/v1/contracts", new
        {
            customerId = kunde, title = "A-Vertrag", termMonths = 12, priceCents = 1000,
            discountPercent = 0, priceIndexPercent = 0, billingInterval = "yearly",
            autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 90,
        });

        var resp = await a.PutAsJsonAsync($"/api/v1/contracts/{vertrag}/assets",
            new { assetIds = new[] { ziel.AssetId } }, Json);
        await AbgelehntAsync(resp, "PUT /contracts/{eigen}/assets mit fremder assetId");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM service_contract_asset WHERE organization_id = @o", ("o", orgA)));
    }

    [Fact]
    public async Task Fremden_Vertrag_abrechnen_wird_abgelehnt()
    {
        var (a, _, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync($"/api/v1/contracts/{ziel.ContractId}/invoice", new { }, Json);
        await AbgelehntAsync(resp, "POST /contracts/{fremd}/invoice");
    }

    // ---------- Benutzer/Techniker als Wurzel ----------

    [Fact]
    public async Task Zuweisen_an_fremden_Techniker_wird_abgelehnt()
    {
        var (a, _, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync("/api/v1/tasks/bulk-assign",
            new { taskIds = new[] { Guid.NewGuid() }, technicianId = ziel.TechnicianId }, Json);
        await AbgelehntAsync(resp, "POST /tasks/bulk-assign mit fremdem technicianId");
    }

    [Fact]
    public async Task Terminieren_auf_fremden_Techniker_wird_abgelehnt()
    {
        var (a, _, _, ziel) = await ZweiBetriebeAsync();
        var start = DateTimeOffset.UtcNow.AddDays(3);

        var resp = await a.PostAsJsonAsync("/api/v1/tasks/bulk-schedule", new
        {
            items = new[]
            {
                new { taskId = Guid.NewGuid(), technicianId = ziel.TechnicianId, start, end = start.AddHours(2) },
            },
            overrideConflicts = false,
        }, Json);
        await AbgelehntAsync(resp, "POST /tasks/bulk-schedule mit fremdem technicianId");
    }

    [Fact]
    public async Task Passwort_eines_fremden_Benutzers_setzen_wird_abgelehnt()
    {
        var (a, _, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync($"/api/v1/users/{ziel.TechnicianId}/password",
            new { password = "uebernommen-123456" }, Json);
        await AbgelehntAsync(resp, "POST /users/{fremd}/password");
    }

    [Fact]
    public async Task Nachricht_an_fremden_Techniker_wird_abgelehnt()
    {
        var (a, orgA, _, ziel) = await ZweiBetriebeAsync();

        var resp = await a.PostAsJsonAsync($"/api/v1/technicians/{ziel.TechnicianId}/messages",
            new { body = "Angriff" }, Json);
        await AbgelehntAsync(resp, "POST /technicians/{fremd}/messages");
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM technician_message WHERE organization_id = @o", ("o", orgA)));
    }

    // ---------- Erfundene Ids: dieselben Wege dürfen kein 500 werfen ----------

    [Fact]
    public async Task Erfundene_Ids_ergeben_Eingabefehler_und_keinen_Serverfehler()
    {
        // Gegenprobe zu allen Angriffen oben: eine frei erfundene Id ist ein EINGABEFEHLER.
        // Schlüge sie als 500 durch, wäre die Ablehnung fremder Ids nur ein FK-Unfall — und der
        // Statuscode-Unterschied „500 (gibt's nirgends) vs. 2xx (gibt's bei jemand anderem)" wäre
        // ein Existenz-Orakel über fremde Datenbestände.
        var (a, _) = await RegisterAsync();
        var kunde = await CreatedIdAsync(a, "/api/v1/customers", new { displayName = "A-Kunde", emailConsent = false });
        var objekt = await CreatedIdAsync(a, $"/api/v1/customers/{kunde}/properties",
            new { label = "A-Objekt", postalCode = "12345" });
        var rechnung = await CreatedIdAsync(a, "/api/v1/invoices", new { customerId = kunde });
        var erfunden = Guid.NewGuid();

        var raum = await a.PostAsJsonAsync($"/api/v1/properties/{objekt}/assets",
            new { roomId = erfunden, label = "Anlage mit erfundenem Raum" }, Json);
        await AbgelehntAsync(raum, "POST assets mit erfundener roomId");

        var kategorie = await a.PostAsJsonAsync($"/api/v1/properties/{objekt}/assets",
            new { categoryId = erfunden, label = "Anlage mit erfundener Art" }, Json);
        await AbgelehntAsync(kategorie, "POST assets mit erfundener categoryId");

        var anlage = await CreatedIdAsync(a, $"/api/v1/properties/{objekt}/assets", new { label = "A-Anlage" });
        var umhaengen = await a.PutAsJsonAsync($"/api/v1/assets/{anlage}",
            new { roomId = erfunden, label = "A-Anlage" }, Json);
        await AbgelehntAsync(umhaengen, "PUT assets mit erfundener roomId");

        var mat = await a.PutAsJsonAsync($"/api/v1/invoices/{rechnung}", new
        {
            title = "Erfunden",
            lines = new[]
            {
                new { description = "Erfundenes Material", quantity = 1m, unitPriceCents = 100, sourceMaterialId = erfunden },
            },
        }, Json);
        await AbgelehntAsync(mat, "PUT invoices mit erfundener sourceMaterialId");
    }

    // ---------- Nummernkreise ----------

    [Fact]
    public async Task Nummernkreise_laufen_je_Betrieb_getrennt()
    {
        // Zwei Betriebe stellen je eine erste Rechnung: BEIDE müssen Nummer 1 bekommen.
        // Ein gemeinsamer Zähler wäre ein Informationsleck (Rückschluss auf das Geschäftsvolumen
        // anderer Betriebe) und ein GoBD-Problem (Lücken im eigenen Nummernkreis).
        var (a, _) = await RegisterAsync();
        var (b, _) = await RegisterAsync();

        async Task<int> ErsteRechnungsnummer(HttpClient c)
        {
            var kunde = await CreatedIdAsync(c, "/api/v1/customers", new { displayName = "Kunde", emailConsent = false });
            var inv = await CreatedIdAsync(c, "/api/v1/invoices", new { customerId = kunde });
            var put = await c.PutAsJsonAsync($"/api/v1/invoices/{inv}", new
            {
                title = "Erste",
                lines = new[] { new { description = "Arbeit", quantity = 1m, unitPriceCents = 10000 } },
            }, Json);
            put.EnsureSuccessStatusCode();
            var status = await c.PostAsJsonAsync($"/api/v1/invoices/{inv}/status", new { status = "issued" }, Json);
            status.EnsureSuccessStatusCode();
            var detail = await c.GetFromJsonAsync<JsonElement>($"/api/v1/invoices/{inv}");
            return detail.GetProperty("number").GetInt32();
        }

        Assert.Equal(1, await ErsteRechnungsnummer(a));
        Assert.Equal(1, await ErsteRechnungsnummer(b));
    }
}
