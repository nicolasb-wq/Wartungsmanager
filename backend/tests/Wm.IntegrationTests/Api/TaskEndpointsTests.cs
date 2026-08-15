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

    /// <summary>
    /// Seed-Jahr = nächstes Jahr. Bewusst RELATIV: mit einem festen Jahr wäre der Seed
    /// irgendwann Vergangenheit, und seit die Aufgabenliste ein Historienfenster hat
    /// (abgeschlossene Aufgaben nur 12 Monate zurück) würde genau das die Tests hier
    /// eines Tages ohne Codeänderung umkippen.
    /// </summary>
    private static readonly int SeedYear = DateOnly.FromDateTime(DateTime.UtcNow).Year + 1;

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
                    DueFrom = new DateOnly(SeedYear, month, 1), DueUntil = new DateOnly(SeedYear, month, 28),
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
        var july = await client.GetFromJsonAsync<JsonElement>($"/api/v1/tasks?month={SeedYear}-07");
        Assert.Equal(2, july.GetArrayLength());

        // postalCode-Präfix
        var plz = await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?postalCode=21");
        Assert.Equal(3, plz.GetArrayLength());
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?postalCode=99")).GetArrayLength());
    }

    /// <summary>
    /// Seedet EINE Aufgabe mit frei wählbarem Fälligkeitsdatum (eigene Anlage+Plan,
    /// damit ux_task_plan_duefrom_open nie kollidiert).
    /// </summary>
    private async Task<Guid> SeedTaskAt(Guid orgId, TaskStatus status, DateOnly dueFrom, string label)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Familie Yilmaz" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id,
            Label = "Objekt", PostalCode = "21073", City = "Hamburg" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = label };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var t = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = status,
            DueFrom = dueFrom, DueUntil = dueFrom.AddDays(27),
        };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, t);
            await ctx.SaveChangesAsync();
        });
        return t.Id;
    }

    [Fact]
    public async Task Aufgabenliste_haelt_Offenes_vollstaendig_und_deckelt_nur_die_Historie()
    {
        // Der Befund: die Liste lieferte JEDE jemals erzeugte Aufgabe der Organisation.
        // Bei zwölf Monaten Vorausplanung je Anlage wächst das mit jedem Betriebsjahr,
        // obwohl keine der fünf Ansichten Altdaten zeigt — und der Techniker spiegelt die
        // ganze Antwort in den Offline-Speicher seines Telefons.
        // Begrenzt wird deshalb nach FACHLICHER Bedeutung: Offenes bleibt vollständig,
        // Erledigtes/Abgesagtes bekommt ein Fenster.
        var (client, orgId) = await RegisterAsync();
        var heute = DateOnly.FromDateTime(DateTime.UtcNow);
        var uralt = heute.AddYears(-3);

        var altErledigt = await SeedTaskAt(orgId, TaskStatus.Completed, uralt, "Alt erledigt");
        var altAbgesagt = await SeedTaskAt(orgId, TaskStatus.Cancelled, uralt, "Alt abgesagt");
        // Jahrealt ÜBERFÄLLIG und jahrealt FEHLGESCHLAGEN: beides ist offene Arbeit und
        // MUSS sichtbar bleiben — genau das darf ein Fenster nie wegschneiden.
        var altOffen = await SeedTaskAt(orgId, TaskStatus.Due, uralt, "Alt überfällig");
        var altFehl = await SeedTaskAt(orgId, TaskStatus.Failed, uralt, "Alt fehlgeschlagen");
        var neuErledigt = await SeedTaskAt(orgId, TaskStatus.Completed, heute, "Neu erledigt");
        var mittelErledigt = await SeedTaskAt(
            orgId, TaskStatus.Completed, heute.AddMonths(-2), "Vor zwei Monaten erledigt");

        static HashSet<Guid> Ids(JsonElement arr)
            => arr.EnumerateArray().Select(e => e.GetProperty("id").GetGuid()).ToHashSet();

        var standard = Ids(await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks"));
        Assert.Contains(altOffen, standard);
        Assert.Contains(altFehl, standard);
        Assert.Contains(neuErledigt, standard);
        Assert.Contains(mittelErledigt, standard);   // innerhalb der zwölf Monate
        Assert.DoesNotContain(altErledigt, standard);
        Assert.DoesNotContain(altAbgesagt, standard);

        // history=all: Prüfung/Export bekommt weiterhin ALLES.
        var alles = Ids(await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?history=all"));
        Assert.Contains(altErledigt, alles);
        Assert.Contains(altAbgesagt, alles);

        // history=0: keine RÜCKSCHAU. Die Grenze ist damit HEUTE — was heute oder später
        // fällig ist, liegt gar nicht in der Vergangenheit und bleibt drin (sonst gäbe es
        // einen Sprung zwischen history=0 und history=1). Offenes bleibt ohnehin.
        var ohne = Ids(await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?history=0"));
        Assert.DoesNotContain(mittelErledigt, ohne);   // vor zwei Monaten fällig ⇒ raus
        Assert.Contains(neuErledigt, ohne);            // heute fällig ⇒ keine Rückschau nötig
        Assert.Contains(altOffen, ohne);
        Assert.Contains(altFehl, ohne);

        // history=48 holt die drei Jahre alten wieder herein.
        var vier = Ids(await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?history=48"));
        Assert.Contains(altErledigt, vier);

        // Unsinnige Rückschau ⇒ 422 statt stiller Vorgabe (sonst denkt der Aufrufer,
        // sein Fenster sei angekommen).
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.GetAsync("/api/v1/tasks?history=vorgestern")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.GetAsync("/api/v1/tasks?history=-3")).StatusCode);
    }

    [Fact]
    public async Task Aufgabenliste_schneidet_am_Netz_ab_und_sagt_es_im_Kopf()
    {
        // Das Historienfenster ist die fachliche Grenze; DIESE hier ist das letzte Netz.
        // Ein Netz, das man nicht prüft, hält im Ernstfall nicht — und stilles Abschneiden
        // wäre schlimmer als eine lange Antwort: die Liste sähe vollständig aus.
        var (client, orgId) = await RegisterAsync();
        var planId = await SeedPlanOnly(orgId);
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(1);

        // In EINER Anweisung als Superuser: 5001 offene Aufgaben mit verschiedenen
        // Fälligkeitsmonaten (ux_task_plan_duefrom_open verlangt verschiedene).
        await Fx.RawExec(
            "INSERT INTO maintenance_task (id, organization_id, plan_id, status, due_from, due_until) "
            + "SELECT gen_random_uuid(), @org, @plan, 'due', @start::date + (n * 40), "
            + "@start::date + (n * 40) + 27 FROM generate_series(0, 5000) AS n",
            ("org", orgId), ("plan", planId), ("start", start));

        var res = await client.GetAsync("/api/v1/tasks");
        var rows = await res.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(5000, rows.GetArrayLength());
        Assert.True(res.Headers.TryGetValues("X-Wm-Result-Truncated", out var flag)
                    && flag.Single() == "true",
            "Abschneiden MUSS am Kopf sichtbar sein — sonst sieht die Liste vollständig aus");
        Assert.Equal("5000", res.Headers.GetValues("X-Wm-Result-Limit").Single());

        // Aufsteigend nach Fälligkeit: weggefallen ist das FERNE Ende, nicht das Dringende.
        Assert.Equal(start.ToString("yyyy-MM-dd"), rows[0].GetProperty("dueFrom").GetString());
    }

    /// <summary>Kunde+Objekt+Anlage+Plan ohne Aufgaben — für Massen-Seeds per SQL.</summary>
    private async Task<Guid> SeedPlanOnly(Guid orgId)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Massenbetrieb" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id,
            Label = "Objekt", PostalCode = "21073", City = "Hamburg" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Kessel" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan);
            await ctx.SaveChangesAsync();
        });
        return plan.Id;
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
