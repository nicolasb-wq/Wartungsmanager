using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Domain.Sales;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>D4 (ADR-0065) — Auswertungen: Jahres-Aggregation über Rechnungen, Angebote,
/// Protokolle und Mängel; office-only, org-scoped.</summary>
public sealed class ReportsEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static int Year => DateTime.UtcNow.Year;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task SeedGraph(Guid orgId)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);

        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Kunde" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Anlage" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Completed,
            DueFrom = new DateOnly(Year, 3, 1), DueUntil = new DateOnly(Year, 3, 31),
        };
        var protocol = new Protocol
        {
            Id = Guid.NewGuid(), TaskId = task.Id, Status = ProtocolStatus.Completed,
            ContentHash = "seed", StartedAt = DateTimeOffset.UtcNow,
            CompletedAt = new DateTimeOffset(Year, 3, 15, 10, 0, 0, TimeSpan.Zero),
        };
        var defect = new Defect
        {
            Id = Guid.NewGuid(), ProtocolId = protocol.Id, Description = "offen",
            Severity = DefectSeverity.Medium, Status = DefectStatus.Open,
        };

        // Rechnungen: bezahlt (Umsatz), offen (nicht fällig), offen+überfällig.
        var paid = Invoice(customer.Id, InvoiceStatus.Paid, line: 10000,
            issued: new DateOnly(Year, 3, 10), due: new DateOnly(Year, 3, 24), paid: new DateOnly(Year, 3, 15), number: 1);
        var open = Invoice(customer.Id, InvoiceStatus.Issued, line: 20000,
            issued: Today, due: Today.AddDays(30), paid: null, number: 2);
        var overdue = Invoice(customer.Id, InvoiceStatus.Issued, line: 5000,
            issued: Today.AddDays(-20), due: Today.AddDays(-5), paid: null, number: 3);

        // Angebote im Jahr: angenommen, abgelehnt, versendet (= offenes Volumen).
        var qAcc = Quote(customer.Id, QuoteStatus.Accepted, 100);
        var qRej = Quote(customer.Id, QuoteStatus.Rejected, 100);
        var qSent = Quote(customer.Id, QuoteStatus.Sent, 30000);

        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task, protocol, defect);
            ctx.AddRange(paid, open, overdue, qAcc, qRej, qSent);
            await ctx.SaveChangesAsync();
        });
    }

    private static Invoice Invoice(Guid customerId, InvoiceStatus status, int line,
        DateOnly issued, DateOnly due, DateOnly? paid, int number) => new()
    {
        Id = Guid.NewGuid(), CustomerId = customerId, Number = number, Status = status,
        TaxRatePercent = 19, SmallBusiness = false, PaymentTermDays = 14,
        IssuedOn = issued, DueOn = due, PaidOn = paid,
        Lines = { new InvoiceLine { Id = Guid.NewGuid(), Position = 1, Description = "Pos", Quantity = 1m, UnitPriceCents = line } },
    };

    private static Quote Quote(Guid customerId, QuoteStatus status, int line) => new()
    {
        Id = Guid.NewGuid(), CustomerId = customerId, Number = Random(), Status = status,
        TaxRatePercent = 19, SmallBusiness = false,
        Lines = { new QuoteLine { Id = Guid.NewGuid(), Position = 1, Description = "Pos", Quantity = 1m, UnitPriceCents = line } },
    };

    private static int _n = 100;
    private static int Random() => _n++;

    [Fact]
    public async Task Jahres_Kennzahlen_stimmen()
    {
        var (client, orgId) = await RegisterAsync();
        await SeedGraph(orgId);

        var r = await client.GetFromJsonAsync<JsonElement>($"/api/v1/reports/yearly?year={Year}");

        // Umsatz: bezahlte Rechnung 100,00 € netto + 19 % = 119,00 € (11900 Cent), im März.
        Assert.Equal(11900, r.GetProperty("revenuePaidCents").GetInt32());
        var byMonth = r.GetProperty("revenueByMonthCents").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        Assert.Equal(11900, byMonth[2]);   // März (Index 2)

        // Offene Posten: 200 € (23800) + 50 € (5950) = 29750; überfällig nur die 50 € (5950).
        Assert.Equal(29750, r.GetProperty("openInvoicesCents").GetInt32());
        Assert.Equal(2, r.GetProperty("openInvoicesCount").GetInt32());
        Assert.Equal(5950, r.GetProperty("overdueInvoicesCents").GetInt32());
        Assert.Equal(1, r.GetProperty("overdueInvoicesCount").GetInt32());

        // Angebote: 3 gesamt, 1 angenommen, 1 abgelehnt, 1 offen (versendet); Volumen 300 € × 1,19 = 357 €.
        Assert.Equal(3, r.GetProperty("quotesTotal").GetInt32());
        Assert.Equal(1, r.GetProperty("quotesAccepted").GetInt32());
        Assert.Equal(1, r.GetProperty("quotesRejected").GetInt32());
        Assert.Equal(1, r.GetProperty("quotesOpen").GetInt32());
        Assert.Equal(35700, r.GetProperty("openQuoteVolumeCents").GetInt32());

        // Wartungen & Mängel.
        Assert.Equal(1, r.GetProperty("protocolsCompleted").GetInt32());
        Assert.Equal(1, r.GetProperty("openDefects").GetInt32());
    }

    [Fact]
    public async Task Fremde_Org_sieht_nur_die_eigenen_Zahlen()
    {
        var (clientA, orgA) = await RegisterAsync();
        await SeedGraph(orgA);
        var (clientB, _) = await RegisterAsync();

        var r = await clientB.GetFromJsonAsync<JsonElement>($"/api/v1/reports/yearly?year={Year}");
        Assert.Equal(0, r.GetProperty("revenuePaidCents").GetInt32());
        Assert.Equal(0, r.GetProperty("quotesTotal").GetInt32());
        Assert.Equal(0, r.GetProperty("openDefects").GetInt32());
    }

    [Fact]
    public async Task Reports_ohne_Auth_ist_401()
    {
        var anon = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/reports/yearly")).StatusCode);
    }
}
