using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Wm.Api.Feed;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ADR-0049 — login-loses Verschieben (öffentlich, ohne Auth). Beweist: signierter Token
/// zeigt NUR die eigene Aufgabe, Wunschtermin landet in der DB (Büro bestätigt später),
/// ungültiger Token / Datum außerhalb des Fensters werden abgewiesen.
///
/// Der Token wird mit dem ECHTEN Server-Secret signiert (aus der DI-FeedOptions) — genau
/// wie in Produktion, wo der Server den Verschiebe-Link erzeugt. (Im Dev/Test würfelt der
/// Host das Feed-Secret je Prozessstart, daher aus dem Container lesen statt raten.)
/// </summary>
public sealed class RescheduleEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private byte[] ServerSecret => Factory.Services.GetRequiredService<FeedOptions>().Secret;
    private string Token(Guid taskId) => RescheduleToken.Create(taskId, ServerSecret);

    private async Task<(Guid TaskId, DateOnly DueFrom, DateOnly DueUntil)> SeedDueTask()
    {
        var (_, orgId) = await RegisterAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var dueFrom = today.AddDays(3);
        var dueUntil = today.AddDays(30);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Erika Beispiel", City = "Hamburg" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt", PostalCode = "20095" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme Keller" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask { Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Due,
            DueFrom = dueFrom, DueUntil = dueUntil };
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task);
            await ctx.SaveChangesAsync();
        });
        return (task.Id, dueFrom, dueUntil);
    }

    [Fact]
    public async Task Gueltiger_Token_zeigt_die_eigene_Aufgabe_mit_Vorschlaegen()
    {
        var (taskId, dueFrom, dueUntil) = await SeedDueTask();
        var pub = Factory.CreateClient();   // OHNE Auth — login-los

        var resp = await pub.GetAsync($"/reschedule/{Token(taskId)}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var v = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Erika Beispiel", v.GetProperty("customerName").GetString());
        Assert.Equal("Gastherme Keller", v.GetProperty("assetLabel").GetString());
        Assert.False(string.IsNullOrEmpty(v.GetProperty("orgName").GetString()));
        Assert.Equal(dueUntil, DateOnly.Parse(v.GetProperty("maxDate").GetString()!));
        Assert.True(v.GetProperty("suggestions").GetArrayLength() >= 1);   // Werktage im Fenster
    }

    [Fact]
    public async Task Ungueltiger_Token_ist_404_ohne_Detail()
    {
        var pub = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await pub.GetAsync("/reschedule/kaputt")).StatusCode);
        // Gültige Struktur, aber falsche Signatur (unbekannte Aufgabe) ⇒ ebenfalls 404.
        Assert.Equal(HttpStatusCode.NotFound, (await pub.GetAsync($"/reschedule/{Token(Guid.NewGuid())}")).StatusCode);
    }

    [Fact]
    public async Task Wunschtermin_wird_gespeichert_und_ist_danach_sichtbar()
    {
        var (taskId, dueFrom, _) = await SeedDueTask();
        var pub = Factory.CreateClient();
        var wunsch = dueFrom.AddDays(2);

        var post = await pub.PostAsJsonAsync($"/reschedule/{Token(taskId)}", new { date = wunsch.ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);

        // In der DB gespeichert (Büro bestätigt später).
        var stored = await Fx.RawScalar(
            "SELECT customer_requested_date FROM maintenance_task WHERE id = @p", ("p", taskId));
        Assert.Equal(wunsch, (DateOnly)stored!);

        // Erneuter View zeigt den Wunsch.
        var v = await (await pub.GetAsync($"/reschedule/{Token(taskId)}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(wunsch, DateOnly.Parse(v.GetProperty("alreadyRequestedDate").GetString()!));
    }

    [Fact]
    public async Task Datum_ausserhalb_des_Fensters_wird_abgewiesen_422()
    {
        var (taskId, _, dueUntil) = await SeedDueTask();
        var pub = Factory.CreateClient();

        // Vor dem frühesten erlaubten Tag (heute).
        var heute = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await pub.PostAsJsonAsync($"/reschedule/{Token(taskId)}", new { date = heute.ToString("yyyy-MM-dd") })).StatusCode);
        // Nach dem Fensterende.
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await pub.PostAsJsonAsync($"/reschedule/{Token(taskId)}", new { date = dueUntil.AddDays(1).ToString("yyyy-MM-dd") })).StatusCode);
    }
}
