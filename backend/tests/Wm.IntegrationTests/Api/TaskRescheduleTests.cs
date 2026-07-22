using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// ADR-0026 (Umterminieren per Klick): POST /tasks/{id}/reschedule legt EINE bereits
/// terminierte Aufgabe auf einen neuen Slot (Techniker wählbar). Ein Terminkonflikt
/// beim Techniker blockiert hart (kein Override); der ursprüngliche Slot bleibt dann.
/// </summary>
public sealed class TaskRescheduleTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private sealed record Seed(Guid TaskA, Guid TaskB, Guid Tech1, Guid Tech2);

    private async Task<Seed> SeedTwoTasksTwoTechs(Guid orgId)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Familie Yilmaz" };
        var property = new Property
        {
            Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt",
            PostalCode = "21073", City = "Hamburg",
        };
        var tech1 = new AppUser
        {
            Id = Guid.NewGuid(), Email = $"t1-{Guid.NewGuid():N}@test.de",
            DisplayName = "K. Meyer", Role = UserRole.Technician,
        };
        var tech2 = new AppUser
        {
            Id = Guid.NewGuid(), Email = $"t2-{Guid.NewGuid():N}@test.de",
            DisplayName = "L. Schmidt", Role = UserRole.Technician,
        };
        var ids = new List<Guid>();
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, tech1, tech2);
            foreach (var month in new[] { 7, 8 })
            {
                var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme Keller" };
                var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
                var t = new MaintenanceTask
                {
                    Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Due,
                    DueFrom = new DateOnly(2027, month, 1), DueUntil = new DateOnly(2027, month, 28),
                };
                ctx.AddRange(asset, plan, t);
                ids.Add(t.Id);
            }
            await ctx.SaveChangesAsync();
        });
        return new Seed(ids[0], ids[1], tech1.Id, tech2.Id);
    }

    /// <summary>Legt (als Admin) einen Nutzer mit Rolle an und liefert dessen eingeloggten Client.</summary>
    private async Task<HttpClient> ClientForRoleAsync(HttpClient admin, string role)
    {
        var email = $"{role}-{Guid.NewGuid():N}@test.de";
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = $"{role} Nutzer", role, password = "geheim-123456" })).StatusCode);
        var client = Factory.CreateClient();
        var token = (await (await client.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = "geheim-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private static object Body(Guid tech, string startIso, string endIso)
        => new { technicianId = tech, start = startIso, end = endIso };

    private static async Task<JsonElement> Reschedule(HttpClient c, Guid taskId, object body)
        => await (await c.PostAsJsonAsync($"/api/v1/tasks/{taskId}/reschedule", body)).Content.ReadFromJsonAsync<JsonElement>();

    private async Task<JsonElement> TaskById(HttpClient c, Guid id)
        => (await c.GetFromJsonAsync<JsonElement>("/api/v1/tasks"))
            .EnumerateArray().First(t => t.GetProperty("id").GetGuid() == id);

    [Fact]
    public async Task Umterminieren_setzt_neuen_Slot_und_erlaubt_Techniker_Wechsel()
    {
        var (client, orgId) = await RegisterAsync();
        var s = await SeedTwoTasksTwoTechs(orgId);

        // Erst-Termin (Tech1, 08:00–09:00).
        var first = await Reschedule(client, s.TaskA, Body(s.Tech1, "2027-07-05T08:00:00Z", "2027-07-05T09:00:00Z"));
        Assert.True(first.GetProperty("success").GetBoolean());
        var afterFirst = await TaskById(client, s.TaskA);
        Assert.Equal("scheduled", afterFirst.GetProperty("status").GetString());
        Assert.Equal(s.Tech1, afterFirst.GetProperty("technicianId").GetGuid());

        // Umterminieren: neuer Slot (10:00–11:00) UND anderer Techniker (Tech2) ⇒ Erfolg.
        var moved = await Reschedule(client, s.TaskA, Body(s.Tech2, "2027-07-05T10:00:00Z", "2027-07-05T11:00:00Z"));
        Assert.True(moved.GetProperty("success").GetBoolean());
        var afterMove = await TaskById(client, s.TaskA);
        Assert.Equal(s.Tech2, afterMove.GetProperty("technicianId").GetGuid());
        Assert.Equal("scheduled", afterMove.GetProperty("status").GetString());
        Assert.StartsWith("2027-07-05T10:00:00", afterMove.GetProperty("scheduledStart").GetString());
    }

    [Fact]
    public async Task Umterminieren_auf_belegten_Techniker_Slot_blockiert_und_laesst_den_alten_Slot()
    {
        var (client, orgId) = await RegisterAsync();
        var s = await SeedTwoTasksTwoTechs(orgId);

        // Tech1 hat B fest von 08:00–09:00.
        Assert.True((await Reschedule(client, s.TaskB, Body(s.Tech1, "2027-08-05T08:00:00Z", "2027-08-05T09:00:00Z")))
            .GetProperty("success").GetBoolean());
        // A liegt zunächst unkritisch bei Tech1 12:00–13:00.
        Assert.True((await Reschedule(client, s.TaskA, Body(s.Tech1, "2027-08-05T12:00:00Z", "2027-08-05T13:00:00Z")))
            .GetProperty("success").GetBoolean());

        // Umterminieren von A auf Tech1 08:30–09:30 kollidiert mit B ⇒ Konflikt, kein Erfolg.
        var clash = await Reschedule(client, s.TaskA, Body(s.Tech1, "2027-08-05T08:30:00Z", "2027-08-05T09:30:00Z"));
        Assert.False(clash.GetProperty("success").GetBoolean());
        Assert.NotEmpty(clash.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(s.TaskB, clash.GetProperty("conflicts")[0].GetProperty("existingTaskId").GetGuid());

        // A behält seinen alten Slot (12:00) — der fehlgeschlagene Umtermin ändert nichts.
        var afterClash = await TaskById(client, s.TaskA);
        Assert.StartsWith("2027-08-05T12:00:00", afterClash.GetProperty("scheduledStart").GetString());
    }

    [Fact]
    public async Task Umterminieren_braucht_Buero_Rolle()
    {
        var (client, orgId) = await RegisterAsync();
        var s = await SeedTwoTasksTwoTechs(orgId);
        // Techniker-Client (nicht office/admin) ⇒ 403.
        var tech = await ClientForRoleAsync(client, "technician");
        var resp = await tech.PostAsJsonAsync($"/api/v1/tasks/{s.TaskA}/reschedule",
            Body(s.Tech1, "2027-07-05T08:00:00Z", "2027-07-05T09:00:00Z"));
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Umterminieren_auf_fremden_oder_unbekannten_Techniker_ist_422()
    {
        var (clientA, orgA) = await RegisterAsync();
        var s = await SeedTwoTasksTwoTechs(orgA);

        // (1) erfundener Techniker-GUID ⇒ 422 (kein Cross-Org-/Orakel-Fenster).
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await clientA.PostAsJsonAsync($"/api/v1/tasks/{s.TaskA}/reschedule",
                Body(Guid.NewGuid(), "2027-07-05T08:00:00Z", "2027-07-05T09:00:00Z"))).StatusCode);

        // (2) ECHTER Techniker, aber aus einer FREMDEN Org ⇒ 422 (org-gescopete Prüfung).
        var (_, orgB) = await RegisterAsync();
        var fremd = await SeedTwoTasksTwoTechs(orgB);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await clientA.PostAsJsonAsync($"/api/v1/tasks/{s.TaskA}/reschedule",
                Body(fremd.Tech1, "2027-07-05T08:00:00Z", "2027-07-05T09:00:00Z"))).StatusCode);

        // A behält seinen Zustand — keine Zuweisung an einen fremden Techniker.
        var afterA = await TaskById(clientA, s.TaskA);
        Assert.True(afterA.GetProperty("technicianId").ValueKind == JsonValueKind.Null);
    }
}
