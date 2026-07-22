using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// B6d — Protokoll-Endpoints über HTTP (Vertrag §6): Start-Idempotenz per
/// Client-UUID, Template-Instanziierung, Item-Patch (Freeze ⇒ 409), lesend-
/// idempotentes complete, Defect-Materialisierung. Der Kern des E2E-Pfads.
/// </summary>
public sealed class ProtocolEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    // Abschlussdatum = heute: der Endpoint weist Zukunftsdaten jetzt als 422 ab.
    private static readonly string Today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");

    private async Task<(HttpClient Client, Guid TaskId)> SeedGasthermeTask()
    {
        var (client, orgId) = await RegisterAsync();
        var catId = (Guid)(await Fx.RawScalar(
            "SELECT id FROM asset_category WHERE name = @n AND organization_id IS NULL",
            ("n", "Gastherme / Gas-Brennwertgerät")))!;

        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Bäckerei Petersen" };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Filiale" };
        var asset = new Asset
        {
            Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme Keller",
            AssetCategoryId = catId,
        };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Scheduled,
            DueFrom = new DateOnly(2027, 7, 1), DueUntil = new DateOnly(2027, 7, 31),
        };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task);
            await ctx.SaveChangesAsync();
        });
        return (client, task.Id);
    }

    [Fact]
    public async Task Checklist_liefert_dieselbe_Vorlage_wie_Start_erzeugt()
    {
        // Offline-Start: der Client cacht die Vorlage über /checklist und muss damit
        // GENAU dasselbe Gerüst bauen, das der Server beim echten Start anlegt.
        var (client, taskId) = await SeedGasthermeTask();

        var checklist = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{taskId}/checklist");
        Assert.Equal(12, checklist.GetArrayLength());

        var started = await (await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol",
            new { clientProtocolId = Guid.NewGuid() })).Content.ReadFromJsonAsync<JsonElement>();
        var items = started.GetProperty("items");

        // Position/Label/Typ/Einheit müssen 1:1 übereinstimmen (Reihenfolge = Position).
        for (var i = 0; i < 12; i++)
        {
            Assert.Equal(items[i].GetProperty("position").GetInt32(),
                checklist[i].GetProperty("position").GetInt32());
            Assert.Equal(items[i].GetProperty("label").GetString(),
                checklist[i].GetProperty("label").GetString());
            Assert.Equal(items[i].GetProperty("itemType").GetString(),
                checklist[i].GetProperty("itemType").GetString());
        }
        // Die Vorlage trägt bewusst KEINE Item-Ids (die entstehen erst beim Start).
        Assert.False(checklist[0].TryGetProperty("id", out _));
    }

    [Fact]
    public async Task Checklist_zu_unbekannter_Aufgabe_ist_404()
    {
        var (client, _) = await SeedGasthermeTask();
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/tasks/{Guid.NewGuid()}/checklist")).StatusCode);
    }

    private static MultipartFormDataContent PhotoForm(byte[] bytes, string mime = "image/jpeg")
    {
        var form = new MultipartFormDataContent();
        var fc = new ByteArrayContent(bytes);
        fc.Headers.ContentType = new(mime);
        form.Add(fc, "file", "mangel.jpg");
        return form;
    }

    [Fact]
    public async Task Foto_binaer_hochladen_ausliefern_und_am_Mangel_anzeigen()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();

        // Mangel setzen (sonst kein DefectDto ⇒ hasPhoto nicht sichtbar).
        await client.PatchAsync($"/api/protocols/{pid}/items/{itemId}", JsonContent.Create(new
        {
            result = "defect",
            defect = new { description = "Riss", severity = "high", repairRecommended = true },
        }));

        // BINÄR hochladen (multipart).
        var bytes = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
        using var up = await client.PostAsync($"/api/protocols/{pid}/items/{itemId}/photo", PhotoForm(bytes));
        Assert.Equal(HttpStatusCode.OK, up.StatusCode);
        Assert.True((await up.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("photoId", out _));

        // Ausliefern: exakt die Bytes zurück.
        var img = await client.GetAsync($"/api/protocols/{pid}/items/{itemId}/photo");
        Assert.Equal(HttpStatusCode.OK, img.StatusCode);
        Assert.Equal("image/jpeg", img.Content.Headers.ContentType!.MediaType);
        Assert.Equal(bytes, await img.Content.ReadAsByteArrayAsync());

        // DTO: hasPhoto == true am Mangel.
        var proto = await client.GetFromJsonAsync<JsonElement>($"/api/protocols/{pid}");
        Assert.True(proto.GetProperty("items")[0].GetProperty("defect").GetProperty("hasPhoto").GetBoolean());

        // Mangel entfernen ⇒ Foto-Ref weg ⇒ 404.
        await client.PatchAsync($"/api/protocols/{pid}/items/{itemId}",
            JsonContent.Create(new { result = "ok", defect = (object?)null }));
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/protocols/{pid}/items/{itemId}/photo")).StatusCode);
    }

    [Fact]
    public async Task Foto_nach_Abschluss_ist_409_eingefroren()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/protocols/{pid}/complete",
            new { signerName = "K", customerAbsent = false, completedOn = Today })).StatusCode);

        // Nach dem Freeze blockt der Trigger das protocol_item-UPDATE ⇒ 409.
        using var resp = await client.PostAsync($"/api/protocols/{pid}/items/{itemId}/photo",
            PhotoForm(new byte[] { 1, 2, 3 }));
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Start_instanziiert_Template_und_ist_idempotent()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var clientProtocolId = Guid.NewGuid();

        var create = await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol",
            new { clientProtocolId });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var p1 = await create.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(clientProtocolId, p1.GetProperty("id").GetGuid());
        Assert.Equal("draft", p1.GetProperty("status").GetString());
        Assert.Equal(12, p1.GetProperty("items").GetArrayLength());   // Gastherme-Vorlage
        var firstItem = p1.GetProperty("items")[0];
        Assert.Equal(10, firstItem.GetProperty("position").GetInt32());
        Assert.Equal(JsonValueKind.Null, firstItem.GetProperty("result").ValueKind);

        // Aufgabe wurde in Arbeit gesetzt (scheduled → in_progress)
        var tasks = await client.GetFromJsonAsync<JsonElement>("/api/tasks?status=in_progress");
        Assert.Equal(1, tasks.GetArrayLength());

        // Idempotenz: gleiche Client-UUID ⇒ 200, dasselbe Protokoll
        var again = await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol", new { clientProtocolId });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(clientProtocolId,
            (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Get_und_Draft_Wiedereinstieg()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol", new { clientProtocolId = pid });

        // get
        var get = await client.GetAsync($"/api/protocols/{pid}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/protocols/{Guid.NewGuid()}")).StatusCode);

        // Draft-Wiedereinstieg über die Aufgabe
        var draft = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{taskId}/protocol-draft");
        Assert.Equal(pid, draft.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task PatchItem_idempotent_und_Messwert()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        // Ein measurement-Item (Abgasmessung CO2, Einheit %)
        var measItem = start.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("itemType").GetString() == "measurement");
        var itemId = measItem.GetProperty("id").GetGuid();

        var patch = await client.PatchAsync($"/api/protocols/{pid}/items/{itemId}",
            JsonContent.Create(new { result = "ok", measuredValue = "9.4", note = "im Sollbereich" }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var patched = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", patched.GetProperty("result").GetString());
        Assert.Equal("9.4", patched.GetProperty("measuredValue").GetString());

        // Idempotent: gleicher Patch ⇒ gleicher Zustand
        var patch2 = await client.PatchAsync($"/api/protocols/{pid}/items/{itemId}",
            JsonContent.Create(new { result = "ok", measuredValue = "9.4", note = "im Sollbereich" }));
        Assert.Equal("9.4",
            (await patch2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("measuredValue").GetString());

        // Unbekannter Prüfpunkt ⇒ 404
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsync(
            $"/api/protocols/{pid}/items/{Guid.NewGuid()}",
            JsonContent.Create(new { result = "ok" }))).StatusCode);
    }

    [Fact]
    public async Task Complete_friert_ein_materialisiert_Defects_und_ist_idempotent()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var items = start.GetProperty("items").EnumerateArray().ToList();

        // Ein Prüfpunkt bekommt einen Mangel
        var defItemId = items[0].GetProperty("id").GetGuid();
        await client.PatchAsync($"/api/protocols/{pid}/items/{defItemId}", JsonContent.Create(new
        {
            result = "defect",
            defect = new { description = "Wärmetauscher stark verrußt", severity = "high", repairRecommended = true },
        }));

        // complete mit Unterschrift
        var complete = await client.PostAsJsonAsync($"/api/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false, completedOn = Today });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var done = await complete.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("completed", done.GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(done.GetProperty("contentHash").GetString()));

        // Defect wurde materialisiert
        Assert.Equal(1L, await Fx.RawScalar(
            "SELECT count(*) FROM defect WHERE protocol_id = @p", ("p", pid)));

        // Aufgabe ist abgeschlossen
        Assert.Equal("completed", await Fx.RawScalar(
            "SELECT status FROM maintenance_task WHERE id = @id", ("id", taskId)));

        // PATCH nach Abschluss ⇒ 409 (Freeze-Trigger)
        var frozen = await client.PatchAsync($"/api/protocols/{pid}/items/{defItemId}",
            JsonContent.Create(new { note = "zu spät" }));
        Assert.Equal(HttpStatusCode.Conflict, frozen.StatusCode);

        // complete erneut ⇒ lesend idempotent, KEIN zweites Defect
        var again = await client.PostAsJsonAsync($"/api/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false, completedOn = Today });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1L, await Fx.RawScalar(
            "SELECT count(*) FROM defect WHERE protocol_id = @p", ("p", pid)));
    }

    [Fact]
    public async Task Complete_ohne_Unterschrift_und_ohne_Abwesenheit_ist_422()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol", new { clientProtocolId = pid });

        var resp = await client.PostAsJsonAsync($"/api/protocols/{pid}/complete",
            new { signerName = (string?)null, customerAbsent = false, completedOn = Today });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);

        // Kunde nicht anwesend ⇒ Abschluss erlaubt
        var absent = await client.PostAsJsonAsync($"/api/protocols/{pid}/complete",
            new { signerName = (string?)null, customerAbsent = true, completedOn = Today });
        Assert.Equal(HttpStatusCode.OK, absent.StatusCode);
    }

    [Fact]
    public async Task Mangelfoto_wird_persistiert_im_DTO_zurueckgegeben_und_materialisiert()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();
        const string photo = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUg==";

        await client.PatchAsync($"/api/protocols/{pid}/items/{itemId}", JsonContent.Create(new
        {
            result = "defect",
            defect = new { description = "Dichtung porös", severity = "medium",
                repairRecommended = true, photoDataUrl = photo },
        }));

        // (K1-Fix) Das Foto reist im DefectDto zurück — vorher war es hart null.
        var reload = await client.GetFromJsonAsync<JsonElement>($"/api/protocols/{pid}");
        var defect = reload.GetProperty("items")[0].GetProperty("defect");
        Assert.Equal(photo, defect.GetProperty("photoDataUrl").GetString());

        // Nach Abschluss ist das Foto am materialisierten defect-Datensatz (den das PDF liest).
        await client.PostAsJsonAsync($"/api/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false, completedOn = Today });
        Assert.Equal(photo, await Fx.RawScalar(
            "SELECT photo_data_url FROM defect WHERE protocol_id = @p", ("p", pid)));

        // Verkaufschancen-Liste meldet hasPhoto=true (ADR-0012), OHNE die Data-URL
        // in die Liste zu ziehen (Foto selbst nur im Protokoll/PDF).
        var chancen = await client.GetFromJsonAsync<JsonElement>("/api/defects");
        var chance = chancen.EnumerateArray().Single(d => d.GetProperty("protocolId").GetGuid() == pid);
        Assert.True(chance.GetProperty("hasPhoto").GetBoolean());
        Assert.False(chance.TryGetProperty("photoDataUrl", out _));   // kein Voll-Foto in der Liste
    }

    [Fact]
    public async Task Complete_mit_Zukunfts_oder_fehlendem_Abschlussdatum_ist_422()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/tasks/{taskId}/protocol", new { clientProtocolId = pid });
        var future = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)).ToString("yyyy-MM-dd");

        // Zukunftsdatum ⇒ 422 (completedOn fließt in die Folge-Fälligkeit).
        var futureResp = await client.PostAsJsonAsync($"/api/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false, completedOn = future });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, futureResp.StatusCode);

        // Feld fehlt ⇒ default(0001-01-01) ⇒ 422 (nicht still auf Uraltdatum setzen).
        var missingResp = await client.PostAsJsonAsync($"/api/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missingResp.StatusCode);
    }
}
