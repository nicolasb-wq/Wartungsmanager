using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wm.Domain.Common;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>Wartungsverträge (ADR-0076 P3) — automatische Abrechnung: „jetzt abrechnen" erzeugt eine
/// gestellte Rechnung für die anstehende Periode und rückt den Vertrag weiter; am Laufzeitende
/// verlängert Auto-Verlängerung, sonst endet die Abrechnung.</summary>
public sealed class ContractBillingTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomer(Guid orgId)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Vertragskunde" };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private static async Task<Guid> ActivateContract(HttpClient client, Guid customerId,
        int termMonths, string interval, int priceCents, bool autoRenew, int? renewTermMonths, DateOnly start)
    {
        var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Heizungswartung", termMonths, priceCents, billingInterval = interval,
            autoRenew, renewTermMonths, noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate", new { startOn = start });
        return id;
    }

    private static async Task<JsonElement> Get(HttpClient client, Guid id)
        => await (await client.GetAsync($"/api/v1/contracts/{id}")).Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> Invoices(HttpClient client)
        => await (await client.GetAsync("/api/v1/invoices?page=1&pageSize=20")).Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Jetzt_abrechnen_erzeugt_eine_gestellte_Rechnung_und_rueckt_weiter()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var y = WmZone.Today().Year;   // V2-B6: Basisjahr relativ ⇒ Start bleibt im Aktivierungsfenster
        var start = new DateOnly(y, 3, 1);
        var id = await ActivateContract(client, customerId, 24, "yearly", 30000, false, null, start);

        var billed = await (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { }))
            .Content.ReadFromJsonAsync<JsonElement>();
        // 24-Monats-Vertrag jährlich: nach der 1. Periode ist der nächste Termin start+12 (< Ende).
        Assert.Equal($"{y + 1}-03-01", billed.GetProperty("nextInvoiceOn").GetString());
        Assert.Equal($"{y}-03-01", billed.GetProperty("lastInvoicedOn").GetString());

        // Es gibt jetzt eine gestellte Rechnung über 30.000 netto + 19 % = 35.700 brutto.
        var inv = (await Invoices(client)).GetProperty("items")[0];
        Assert.Equal("issued", inv.GetProperty("status").GetString());
        Assert.Equal(35700, inv.GetProperty("grossCents").GetInt64());
        // Titel trägt die Vertragsnummer + Zeitraum.
        var invDetail = await (await client.GetAsync($"/api/v1/invoices/{inv.GetProperty("id").GetGuid()}"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("Wartungsvertrag Nr. 1", invDetail.GetProperty("title").GetString());

        // Zweite Periode abrechnen ⇒ Ende erreicht, ohne Verlängerung endet die Abrechnung.
        var billed2 = await (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, billed2.GetProperty("nextInvoiceOn").ValueKind);
        Assert.Equal(2, (await Invoices(client)).GetProperty("total").GetInt32());

        // Nichts mehr abzurechnen ⇒ 422.
        var third = await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, third.StatusCode);
    }

    [Fact]
    public async Task Jetzt_abrechnen_datiert_die_Rechnung_auf_heute_nicht_in_die_Zukunft()
    {
        // MED-1: „Jetzt abrechnen" darf eine noch NICHT fällige Periode vorab fakturieren (der
        // abgedeckte Zeitraum liegt dann in der Zukunft) — aber das RECHNUNGSDATUM ist der
        // Ausstellungstag (heute), nie ein Zukunftsdatum. Sonst trüge ein reales, fortlaufend
        // nummeriertes Beleg ein Datum in der Zukunft (GoBD-Verstoß: falsches Steuerjahr im
        // Export, Nummer außer der Reihe).
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var heute = WmZone.Today();
        var future = heute.AddMonths(2);   // Vertragsbeginn in der Zukunft ⇒ NextInvoiceOn in der Zukunft
        var id = await ActivateContract(client, customerId, 24, "yearly", 30000, false, null, future);

        var resp = await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var inv = await TestData.InTx(ctx, () => ctx.Invoices.SingleAsync(i => i.SourceContractId == id));
        Assert.Equal(heute, inv.IssuedOn);                 // Rechnungsdatum = heute, NICHT der Zukunftsstart
        Assert.True(inv.DueOn < future,                    // Fälligkeit ist von heute abgeleitet, nicht vom Zukunftsdatum
            $"DueOn {inv.DueOn} sollte vor dem Zukunftsdatum {future} liegen (heute+Zahlungsziel).");
        Assert.Equal(future, inv.BilledPeriodStart);       // abgedeckte Periode bleibt die Zukunft (Idempotenz-Schlüssel)
    }

    [Fact]
    public async Task Auto_Verlaengerung_verlaengert_das_Ende_und_rechnet_weiter()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var y = WmZone.Today().Year;   // V2-B6: Basisjahr relativ ⇒ Start bleibt im Aktivierungsfenster [heute-18M, heute+12M]
        var start = new DateOnly(y, 1, 1);
        // 12-Monats-Vertrag, jährlich, Auto-Verlängerung um 12 Monate.
        var id = await ActivateContract(client, customerId, 12, "yearly", 20000, true, 12, start);

        var billed = await (await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { }))
            .Content.ReadFromJsonAsync<JsonElement>();
        // Nächster Termin = Ende (start+12M) ⇒ Auto-Verlängerung: Ende auf start+24M, weiter abrechnen.
        Assert.Equal($"{y + 1}-01-01", billed.GetProperty("nextInvoiceOn").GetString());
        Assert.Equal($"{y + 2}-01-01", billed.GetProperty("endOn").GetString());
    }

    [Fact]
    public async Task Monatliche_Abrechnung_rueckt_um_einen_Monat()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var y = WmZone.Today().Year;   // V2-B6: Basisjahr relativ ⇒ Start bleibt im Aktivierungsfenster [heute-18M, heute+12M]
        var start = new DateOnly(y, 1, 1);
        var id = await ActivateContract(client, customerId, 24, "monthly", 5000, false, null, start);

        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        var c = await Get(client, id);
        Assert.Equal($"{y}-02-01", c.GetProperty("nextInvoiceOn").GetString());   // +1 Monat
    }

    [Fact]
    public async Task Preisgleitklausel_erhoeht_den_Preis_bei_Verlaengerung()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var y = WmZone.Today().Year;   // V2-B6: Basisjahr relativ ⇒ Start bleibt im Aktivierungsfenster [heute-18M, heute+12M]
        var start = new DateOnly(y, 1, 1);
        // 12-Monats-Vertrag, jährlich, Auto-Verlängerung, +3 % Preisgleitklausel, 300 €.
        var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Indexwartung", termMonths = 12, priceCents = 30000, discountPercent = 0,
            priceIndexPercent = 3, billingInterval = "yearly", autoRenew = true, renewTermMonths = 12,
            noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate", new { startOn = start });

        // Erste Periode: Preis noch 300 € (Verlängerung tritt am Laufzeitende ein).
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        var afterFirst = await Get(client, id);
        Assert.Equal(30900, afterFirst.GetProperty("priceCents").GetInt32());   // +3 % zur neuen Laufzeit
        Assert.Equal($"{y + 2}-01-01", afterFirst.GetProperty("endOn").GetString());
    }

    [Fact]
    public async Task Vertragsrabatt_reduziert_die_Rechnung()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        // 300 € jährlich, 10 % Rabatt ⇒ effektiv 270 € netto + 19 % = 321,30 € brutto.
        var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Rabattwartung", termMonths = 24, priceCents = 30000, discountPercent = 10,
            billingInterval = "yearly", autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var detail = await Get(client, id);
        Assert.Equal(10, detail.GetProperty("discountPercent").GetInt32());
        Assert.Equal(27000, detail.GetProperty("effectivePriceCents").GetInt32());

        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate", new { });
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });

        var inv = (await Invoices(client)).GetProperty("items")[0];
        Assert.Equal(32130, inv.GetProperty("grossCents").GetInt64());   // 27.000 × 1,19
        var invDetail = await (await client.GetAsync($"/api/v1/invoices/{inv.GetProperty("id").GetGuid()}"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("abzgl. 10 % Rabatt", invDetail.GetProperty("lines")[0].GetProperty("description").GetString());
    }

    [Fact]
    public async Task Monatsende_Abrechnung_rastet_driftfrei_ein()
    {
        // Review-Fix F1: Start am 31. — der nächste Termin darf nicht bei 28. „hängenbleiben",
        // sondern rastet wieder auf den 31. ein, wo der Monat es zulässt (kein 13. Monat).
        // V2-B6: Startdatum RELATIV zu heute (31.01. des laufenden Jahres) statt hartkodiert 2025 —
        // bleibt im Aktivierungsfenster [heute-18M, heute+12M] (ContractEndpoints), statt mit
        // fortschreitender Zeit daraus zu fallen und den Test ohne echten Grund rot zu färben.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var jan31 = new DateOnly(WmZone.Today().Year, 1, 31);
        // Feb-Ende leapjahrsicher (28. oder 29., je nach Jahr); März hat immer 31.
        var febEnd = new DateOnly(jan31.Year, 2, 1).AddMonths(1).AddDays(-1);
        var mar31 = new DateOnly(jan31.Year, 3, 31);
        static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var id = await ActivateContract(client, customerId, 12, "monthly", 5000, false, null, jan31);

        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        Assert.Equal(Iso(febEnd), (await Get(client, id)).GetProperty("nextInvoiceOn").GetString());
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        Assert.Equal(Iso(mar31), (await Get(client, id)).GetProperty("nextInvoiceOn").GetString());   // NICHT Feb-Ende (drift-free)
    }

    [Fact]
    public async Task Geloeschter_Kunde_wird_nicht_mehr_abgerechnet()
    {
        // Review-Fix F2: Kunde löschen ⇒ aktive Verträge werden beendet, „jetzt abrechnen" scheitert,
        // und der Job erzeugt keine Rechnung.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var id = await ActivateContract(client, customerId, 24, "yearly", 30000, false, null,
            new DateOnly(WmZone.Today().Year, 3, 1));   // V2-B6: relativ

        var del = await client.DeleteAsync($"/api/v1/customers/{customerId}");
        Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);

        // Vertrag ist jetzt gekündigt, keine weitere Abrechnung.
        var c = await Get(client, id);
        Assert.Equal("cancelled", c.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, c.GetProperty("nextInvoiceOn").ValueKind);

        var resp = await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Entwurf_kann_nicht_abgerechnet_werden()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "X", termMonths = 12, priceCents = 1000, billingInterval = "yearly",
            autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 30,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var resp = await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    /// <summary>Läuft der Abrechnungsjob (RunDueAsync) den ContractBillingService im Tenant-Scope,
    /// so wie es der Nightly-Job tut.</summary>
    private async Task RunContractBillingJob(Guid orgId)
    {
        using var scope = Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().OrganizationId = orgId;
        await scope.ServiceProvider.GetRequiredService<Wm.Infrastructure.Billing.ContractBillingService>()
            .RunDueAsync(WmZone.Today());
    }

    [Fact]
    public async Task Verzoegerter_Job_rechnet_Schlussperiode_ab_bevor_der_Vertrag_auslaeuft()
    {
        // Prüfbefund: ExpireEndedAsync lief VOR der Fällig-Auswahl. Ein 1-Monats-Vertrag, vor
        // 2 Monaten begonnen (Laufzeitende ~1 Monat in der Vergangenheit), dessen einzige Periode
        // wegen eines Job-Ausfalls NICHT abgerechnet ist, wurde dadurch zuerst „ausgelaufen" und
        // dann übersprungen — die Schlussrechnung ging verloren. Jetzt: erst abrechnen, dann auslaufen.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var start = WmZone.Today().AddMonths(-2);
        var id = await ActivateContract(client, customerId, 1, "monthly", 5000, false, null, start);

        // Nachgeholter Job: die Schlussrechnung MUSS entstehen (nicht durch vorzeitiges Auslaufen verloren).
        await RunContractBillingJob(orgId);

        var invs = await Invoices(client);
        Assert.Equal(1, invs.GetProperty("total").GetInt32());
        Assert.Equal("issued", invs.GetProperty("items")[0].GetProperty("status").GetString());

        var c = await Get(client, id);
        Assert.Equal(JsonValueKind.Null, c.GetProperty("nextInvoiceOn").ValueKind);   // fertig abgerechnet
        Assert.Equal("active", c.GetProperty("status").GetString());                   // erst im nächsten Lauf auslaufen

        // Nächster Lauf: nichts mehr offen ⇒ der Vertrag darf jetzt auslaufen.
        await RunContractBillingJob(orgId);
        Assert.Equal("expired", (await Get(client, id)).GetProperty("status").GetString());
    }
}
