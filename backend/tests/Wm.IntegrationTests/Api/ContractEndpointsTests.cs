using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Common;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>Wartungsverträge (ADR-0076) — Verwaltung + Lebenszyklus: anlegen (Entwurf ohne Nummer),
/// bearbeiten (nur Entwurf), aktivieren (Nummer + Start/Ende + erste Abrechnung), kündigen. office-only.</summary>
public sealed class ContractEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomer(Guid orgId, string name = "Kunde")
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = name };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private static object DraftBody(Guid customerId) => new
    {
        customerId, title = "Wartung Heizung", notes = "jährliche Wartung",
        termMonths = 24, priceCents = 30000, billingInterval = "yearly",
        autoRenew = true, renewTermMonths = 12, noticePeriodDays = 90,
    };

    [Fact]
    public async Task Lebenszyklus_Anlegen_Bearbeiten_Aktivieren_Kuendigen()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);

        // Anlegen ⇒ Entwurf, keine Nummer.
        var created = await (await client.PostAsJsonAsync("/api/v1/contracts", DraftBody(customerId)))
            .Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("draft", created.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("number").ValueKind);
        Assert.Equal(24, created.GetProperty("termMonths").GetInt32());

        // Entwurf bearbeiten (Preis + Intervall).
        var updated = await (await client.PutAsJsonAsync($"/api/v1/contracts/{id}", new
        {
            customerId, title = "Wartung Heizung + Gastherme", termMonths = 24, priceCents = 36000,
            billingInterval = "yearly", autoRenew = true, renewTermMonths = 12, noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(36000, updated.GetProperty("priceCents").GetInt32());

        // Aktivieren ab einem festen Startdatum ⇒ Nummer, Start/Ende (Start + 24 Monate), erste Abrechnung = Start.
        // V2-B6: Basisjahr relativ ⇒ Start bleibt im Aktivierungsfenster [heute-18M, heute+12M].
        var y = WmZone.Today().Year;
        var start = new DateOnly(y, 3, 1);
        var activated = await (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate", new { startOn = start }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("active", activated.GetProperty("status").GetString());
        Assert.Equal(1, activated.GetProperty("number").GetInt32());
        Assert.Equal($"{y}-03-01", activated.GetProperty("startOn").GetString());
        Assert.Equal($"{y + 2}-03-01", activated.GetProperty("endOn").GetString());
        Assert.Equal($"{y}-03-01", activated.GetProperty("nextInvoiceOn").GetString());

        // Nach Aktivierung ist keine Entwurfs-Bearbeitung mehr möglich (409).
        var edit = await client.PutAsJsonAsync($"/api/v1/contracts/{id}", DraftBody(customerId));
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);

        // Kündigen.
        var cancelled = await (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/cancel", new { note = "Kunde verkauft" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("cancelled", cancelled.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, cancelled.GetProperty("nextInvoiceOn").ValueKind);

        // Liste enthält den (gekündigten) Vertrag.
        var list = await (await client.GetAsync("/api/v1/contracts?page=1&pageSize=20")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(list.GetProperty("total").GetInt32() >= 1);
    }

    [Fact]
    public async Task Ungueltige_Laufzeit_ist_422()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var resp = await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "X", termMonths = 0, priceCents = 1000, billingInterval = "yearly",
            autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 30,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Aktivierungsfenster_wird_an_den_Grenzen_exakt_geprueft()
    {
        // Fenster [heute-18M, heute+12M] INKLUSIVE. Vorher prüfte nur ein Mittendrin-Fall; ein
        // Verschieben der Grenzen (z. B. auf -6M oder +2J) wäre dabei unentdeckt geblieben.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var heute = WmZone.Today();

        async Task<HttpStatusCode> Aktiviere(DateOnly startOn)
        {
            var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
            {
                customerId, title = "Fenster", termMonths = 12, priceCents = 12000, billingInterval = "yearly",
                autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 90,
            })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            return (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate", new { startOn })).StatusCode;
        }

        // Untere Grenze inklusive; ein Tag früher ⇒ 422.
        Assert.Equal(HttpStatusCode.OK, await Aktiviere(heute.AddMonths(-18)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Aktiviere(heute.AddMonths(-18).AddDays(-1)));
        // Obere Grenze inklusive; ein Tag später ⇒ 422.
        Assert.Equal(HttpStatusCode.OK, await Aktiviere(heute.AddYears(1)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Aktiviere(heute.AddYears(1).AddDays(1)));
    }

    [Fact]
    public async Task Summary_liefert_MRR_ARR_und_auslaufende_Vertraege()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId, "Umsatzkunde");

        // Ein monatlicher Vertrag über 100 €/Monat (⇒ 1.200 €/Jahr) mit kurzer Laufzeit (läuft in ~1
        // Monat aus). Monatlich, damit Laufzeit 1 zum Intervall passt (F9).
        var kurz = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Jahreswartung", termMonths = 1, priceCents = 10000,
            billingInterval = "monthly", autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 30,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/contracts/{kurz}/activate", new { });   // Start heute ⇒ Ende in 1 Monat

        // Ein monatlicher Vertrag über 100 €/Monat (⇒ 1.200 €/Jahr), lange Laufzeit.
        var lang = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Monatswartung", termMonths = 36, priceCents = 10000,
            billingInterval = "monthly", autoRenew = true, renewTermMonths = 12, noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/contracts/{lang}/activate", new { });

        var s = await (await client.GetAsync("/api/v1/contracts/summary")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, s.GetProperty("activeCount").GetInt32());
        Assert.Equal(240000, s.GetProperty("arrCents").GetInt32());   // 1.200 € + 1.200 € = 2.400 €/Jahr
        Assert.Equal(20000, s.GetProperty("mrrCents").GetInt32());    // 2.400 €/Jahr ⇒ 200 €/Monat

        // Nur der kurze Vertrag läuft im 90-Tage-Fenster aus.
        var expiring = s.GetProperty("expiring");
        Assert.Equal(1, expiring.GetArrayLength());
        Assert.Equal("Jahreswartung", expiring[0].GetProperty("title").GetString());
        Assert.False(expiring[0].GetProperty("autoRenew").GetBoolean());
    }

    [Fact]
    public async Task Laufzeit_muss_zum_Abrechnungsintervall_passen()
    {
        // Review-Fix F9: 14 Monate quartalsweise geht nicht auf ⇒ 422.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var resp = await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Krumm", termMonths = 14, priceCents = 30000, discountPercent = 0,
            priceIndexPercent = 0, billingInterval = "quarterly", autoRenew = false,
            renewTermMonths = (int?)null, noticePeriodDays = 90,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);

        // 15 Monate quartalsweise (5 Quartale) passt ⇒ 201.
        var ok = await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Glatt", termMonths = 15, priceCents = 30000, discountPercent = 0,
            priceIndexPercent = 0, billingInterval = "quarterly", autoRenew = false,
            renewTermMonths = (int?)null, noticePeriodDays = 90,
        });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Fact]
    public async Task Preis_ueber_Obergrenze_und_krumme_Verlaengerung_sind_422()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);

        // F15: Preis > 1 Mio € ⇒ 422.
        var teuer = await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Zu teuer", termMonths = 12, priceCents = 100_000_001, discountPercent = 0,
            priceIndexPercent = 0, billingInterval = "yearly", autoRenew = false,
            renewTermMonths = (int?)null, noticePeriodDays = 90,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, teuer.StatusCode);

        // F16: Verlängerung 14 Monate passt nicht zu jährlich ⇒ 422.
        var krumm = await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Krumme Verlängerung", termMonths = 12, priceCents = 30000, discountPercent = 0,
            priceIndexPercent = 0, billingInterval = "yearly", autoRenew = true,
            renewTermMonths = 14, noticePeriodDays = 90,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, krumm.StatusCode);
    }

    [Fact]
    public async Task Aktivieren_eines_gekuendigten_Vertrags_ist_verboten()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", DraftBody(customerId)))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/cancel", new { });   // Entwurf verwerfen

        var resp = await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);   // Validator.Single ⇒ 422
    }

    [Fact]
    public async Task Aktivieren_mit_absurdem_Startdatum_wird_abgewiesen_massvolles_Rueckdatieren_bleibt_erlaubt()
    {
        // v2-Fund V2-1 (= P-11, dessen Fix nur dokumentiert war): `startOn` steuert EndOn und
        // NextInvoiceOn. Ein Datum Jahre in der Vergangenheit erzeugte rückwirkende Abrechnung
        // und einen bereits abgelaufenen „aktiven" Vertrag, eines Jahre voraus bläht das ARR auf.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var heute = DateOnly.FromDateTime(DateTime.UtcNow);

        async Task<HttpStatusCode> Aktiviere(DateOnly start)
        {
            var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", DraftBody(customerId)))
                .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            return (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate",
                new { startOn = start })).StatusCode;
        }

        // Unfug: 3 Jahre zurück, 3 Jahre voraus ⇒ beide abgewiesen.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Aktiviere(heute.AddYears(-3)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Aktiviere(heute.AddYears(3)));

        // Gegenprobe: 6 Monate zurück (Vertrag „zum Jahresanfang" aktiviert) ⇒ akzeptiert.
        // Ohne diese wäre nicht belegt, dass die Ablehnung am ABSURDEN Datum liegt und nicht
        // daran, dass Rückdatieren generell scheitert (das MUSS möglich bleiben, sonst brächen
        // die Abrechnungs-Nachhol-Tests).
        Assert.Equal(HttpStatusCode.OK, await Aktiviere(heute.AddMonths(-6)));
    }
}
