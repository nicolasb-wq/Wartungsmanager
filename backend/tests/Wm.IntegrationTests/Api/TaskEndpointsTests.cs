using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// B6c — Aufgaben-Endpoints über HTTP (Vertrag §5). Die Aufgabenkette wird per
/// EF direkt in die Org des HTTP-Clients geseedet (Tasks entstehen sonst nur
/// über die datumsabhängige Generierung — hier sollen die Stati deterministisch sein).
/// </summary>
public sealed class TaskEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private sealed record Seed(IReadOnlyList<Guid> TaskIds, Guid TechnicianId);

    private async Task<Seed> SeedChain(Guid orgId, params (TaskStatus Status, int Month)[] tasks)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);

        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Familie Yilmaz" };
        var property = new Property
        {
            Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt",
            PostalCode = "21073", City = "Hamburg",
        };
        var tech = new AppUser
        {
            Id = Guid.NewGuid(), Email = $"tech-{Guid.NewGuid():N}@test.de",
            DisplayName = "K. Meyer", Role = UserRole.Technician,
        };
        var ids = new List<Guid>();
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, tech);
            foreach (var (status, month) in tasks)
            {
                // Eigene Anlage+Plan je Aufgabe — so kann ux_task_plan_duefrom_open
                // (plan_id, due_from) nie zwischen zwei Seed-Aufgaben kollidieren.
                var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme Keller" };
                var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
                var t = new MaintenanceTask
                {
                    Id = Guid.NewGuid(), PlanId = plan.Id, Status = status,
                    DueFrom = new DateOnly(2027, month, 1), DueUntil = new DateOnly(2027, month, 28),
                };
                ctx.AddRange(asset, plan, t);
                ids.Add(t.Id);
            }
            await ctx.SaveChangesAsync();
        });
        return new Seed(ids, tech.Id);
    }

    [Fact]
    public async Task Technicians_listet_nur_aktive_Techniker()
    {
        var (client, orgId) = await RegisterAsync();
        var seed = await SeedChain(orgId, (TaskStatus.Due, 7));

        var techs = await client.GetFromJsonAsync<JsonElement>("/api/v1/technicians");
        Assert.Equal(1, techs.GetArrayLength());   // der Register-Admin ist KEIN Techniker
        Assert.Equal(seed.TechnicianId, techs[0].GetProperty("id").GetGuid());
        Assert.Equal("K. Meyer", techs[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Tasks_Liste_mit_Anzeigefeldern_und_Filtern()
    {
        var (client, orgId) = await RegisterAsync();
        await SeedChain(orgId, (TaskStatus.Due, 7), (TaskStatus.Scheduled, 8), (TaskStatus.Completed, 7));

        var all = await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks");
        Assert.Equal(3, all.GetArrayLength());
        var first = all[0];
        Assert.Equal("Gastherme Keller", first.GetProperty("assetLabel").GetString());
        Assert.Equal("Familie Yilmaz", first.GetProperty("customerName").GetString());
        Assert.Equal("21073", first.GetProperty("postalCode").GetString());

        // status-Filter (Drahtwert)
        var due = await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?status=due");
        Assert.Equal(1, due.GetArrayLength());
        Assert.Equal("due", due[0].GetProperty("status").GetString());

        // month-Filter
        var july = await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?month=2027-07");
        Assert.Equal(2, july.GetArrayLength());

        // postalCode-Präfix
        var plz = await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?postalCode=21");
        Assert.Equal(3, plz.GetArrayLength());
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?postalCode=99")).GetArrayLength());
    }

    [Fact]
    public async Task StatusChange_erlaubt_verboten_unbekannt()
    {
        var (client, orgId) = await RegisterAsync();
        var seed = await SeedChain(orgId, (TaskStatus.Due, 7));
        var taskId = seed.TaskIds[0];

        // due → scheduled erlaubt ⇒ 200 mit aktualisiertem Status
        var ok = await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/status", new { target = "scheduled" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("scheduled",
            (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        // scheduled → completed verboten ⇒ 409
        var conflict = await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/status", new { target = "completed" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        // unbekannte Aufgabe ⇒ 404
        var missing = await client.PostAsJsonAsync($"/api/v1/tasks/{Guid.NewGuid()}/status", new { target = "scheduled" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task BulkAssign_Erfolge_und_Teilfehler()
    {
        var (client, orgId) = await RegisterAsync();
        var seed = await SeedChain(orgId, (TaskStatus.Due, 7), (TaskStatus.Completed, 7));
        var (dueId, completedId) = (seed.TaskIds[0], seed.TaskIds[1]);

        var resp = await client.PostAsJsonAsync("/api/v1/tasks/bulk-assign",
            new { taskIds = new[] { dueId, completedId }, technicianId = seed.TechnicianId });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var outcomes = await resp.Content.ReadFromJsonAsync<JsonElement>();

        var dueOut = outcomes.EnumerateArray().First(o => o.GetProperty("taskId").GetGuid() == dueId);
        var compOut = outcomes.EnumerateArray().First(o => o.GetProperty("taskId").GetGuid() == completedId);
        Assert.True(dueOut.GetProperty("success").GetBoolean());
        Assert.False(compOut.GetProperty("success").GetBoolean());
        Assert.Equal("Status „Erledigt“ erlaubt keine Zuweisung.", compOut.GetProperty("error").GetString());

        // Der due-Task wurde scheduled + Techniker gesetzt
        var tasks = await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?status=scheduled");
        Assert.Equal(1, tasks.GetArrayLength());
        Assert.Equal(seed.TechnicianId, tasks[0].GetProperty("technicianId").GetGuid());
    }

    [Fact]
    public async Task BulkAssign_Validierung()
    {
        var (client, orgId) = await RegisterAsync();
        var seed = await SeedChain(orgId, (TaskStatus.Due, 7));

        // leere Auswahl ⇒ 422
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync("/api/v1/tasks/bulk-assign",
                new { taskIds = Array.Empty<Guid>(), technicianId = seed.TechnicianId })).StatusCode);

        // unbekannter Techniker ⇒ 422
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync("/api/v1/tasks/bulk-assign",
                new { taskIds = seed.TaskIds, technicianId = Guid.NewGuid() })).StatusCode);
    }

    [Fact]
    public async Task RLS_fremde_Org_sieht_keine_Aufgaben()
    {
        var (_, orgA) = await RegisterAsync();
        await SeedChain(orgA, (TaskStatus.Due, 7));

        var clientB = await RegisterClientAsync();
        Assert.Equal(0, (await clientB.GetFromJsonAsync<JsonElement>("/api/v1/tasks")).GetArrayLength());
    }
}
