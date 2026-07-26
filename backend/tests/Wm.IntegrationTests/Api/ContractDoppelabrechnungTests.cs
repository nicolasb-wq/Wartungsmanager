using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// TIEFENPRÜFUNG P-10 — Dieselbe Vertragsperiode darf NIE zweimal abgerechnet werden.
///
/// Vorher trug eine Vertragsrechnung keinen Bezug zum Vertrag und keine Periodenangabe. Damit gab es
/// nichts, woran die Datenbank eine Doppelabrechnung hätte erkennen können: zwei gleichzeitige
/// „Jetzt abrechnen" (zweiter Tab, oder ein Klick während der Nachtjob dieselbe Org bearbeitet)
/// lasen beide denselben Termin und erzeugten beide eine gestellte Rechnung — der Kunde wurde real
/// doppelt belastet.
///
/// Migration 051 macht das strukturell unmöglich: UNIQUE (organization_id, source_contract_id,
/// billed_period_start). Dieser Test stellt genau den Ausgang des Rennens nach — der Vertrag zeigt
/// wieder auf eine bereits abgerechnete Periode — und prüft, dass KEINE zweite Rechnung entsteht.
/// </summary>
public sealed class ContractDoppelabrechnungTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task<Guid> SeedCustomer(Guid orgId)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Vertragskunde" };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private static async Task<Guid> ActivateContract(HttpClient client, Guid customerId, DateOnly start)
    {
        var id = (await (await client.PostAsJsonAsync("/api/v1/contracts", new
        {
            customerId, title = "Heizungswartung", termMonths = 24, priceCents = 30000,
            billingInterval = "yearly", autoRenew = false, renewTermMonths = (int?)null, noticePeriodDays = 90,
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/activate", new { startOn = start });
        return id;
    }

    private static async Task<int> InvoiceCount(HttpClient client)
        => (await (await client.GetAsync("/api/v1/invoices?page=1&pageSize=50"))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").GetArrayLength();

    [Fact]
    public async Task Dieselbe_Periode_wird_kein_zweites_Mal_abgerechnet()
    {
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        // Start bewusst innerhalb des erlaubten Rückdatierungsfensters (P-11).
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30);
        var id = await ActivateContract(client, customerId, start);

        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        Assert.Equal(1, await InvoiceCount(client));

        // Rennen nachstellen: der Vertrag zeigt wieder auf die BEREITS abgerechnete Periode —
        // genau der Zustand, den ein zweiter, gleichzeitiger Aufruf gelesen hätte.
        await using (var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId }))
        {
            await TestData.InTx(ctx, async () =>
            {
                await ctx.ServiceContracts.Where(c => c.Id == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.NextInvoiceOn, start));
            });
        }

        var zweiter = await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        Assert.True(zweiter.IsSuccessStatusCode,
            $"Der zweite Aufruf darf nicht mit einem Fehler enden, sondern still nichts tun (war: {zweiter.StatusCode}).");

        // Der eigentliche Beweis: es gibt weiterhin GENAU EINE Rechnung.
        Assert.Equal(1, await InvoiceCount(client));
    }

    [Fact]
    public async Task Die_naechste_Periode_wird_normal_abgerechnet()
    {
        // Gegenprobe: Die Sperre darf NUR die Wiederholung derselben Periode treffen —
        // die reguläre Folgeperiode muss weiterhin abgerechnet werden können, sonst hätte
        // der Fix die Vertragsabrechnung stillgelegt.
        var (client, orgId) = await RegisterAsync();
        var customerId = await SeedCustomer(orgId);
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30);
        var id = await ActivateContract(client, customerId, start);

        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });
        await client.PostAsJsonAsync($"/api/v1/contracts/{id}/invoice", new { });   // Folgeperiode

        Assert.Equal(2, await InvoiceCount(client));
    }
}
