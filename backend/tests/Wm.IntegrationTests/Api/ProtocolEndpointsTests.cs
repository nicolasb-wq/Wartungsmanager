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

    private async Task<(HttpClient Client, Guid TaskId)> SeedGasthermeTask(
        TaskStatus status = TaskStatus.Scheduled)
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
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = status,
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

        var checklist = await client.GetFromJsonAsync<JsonElement>($"/api/v1/tasks/{taskId}/checklist");
        Assert.Equal(12, checklist.GetArrayLength());

        var started = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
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
            (await client.GetAsync($"/api/v1/tasks/{Guid.NewGuid()}/checklist")).StatusCode);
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
    public async Task Mehrere_Fotos_hochladen_auflisten_ausliefern_und_loeschen()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();

        // Mangel setzen (sonst kein DefectDto ⇒ photoIds nicht sichtbar).
        await client.PatchAsync($"/api/v1/protocols/{pid}/items/{itemId}", JsonContent.Create(new
        {
            result = "defect",
            defect = new { description = "Riss", severity = "high", repairRecommended = true },
        }));

        // ZWEI Fotos BINÄR hochladen (025, 1→N).
        var bytes1 = new byte[] { 1, 2, 3, 4, 5 };
        var bytes2 = new byte[] { 9, 8, 7, 6 };
        var id1 = (await (await client.PostAsync($"/api/v1/protocols/{pid}/items/{itemId}/photos",
            PhotoForm(bytes1))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("photoId").GetGuid();
        var id2 = (await (await client.PostAsync($"/api/v1/protocols/{pid}/items/{itemId}/photos",
            PhotoForm(bytes2))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("photoId").GetGuid();

        // Liste: beide Ids (Aufnahmereihenfolge).
        var list = await client.GetFromJsonAsync<JsonElement>($"/api/v1/protocols/{pid}/items/{itemId}/photos");
        var ids = list.GetProperty("photoIds").EnumerateArray().Select(e => e.GetGuid()).ToList();
        Assert.Equal(new[] { id1, id2 }, ids);

        // Ausliefern: exakt die Bytes je Foto.
        var img2 = await client.GetAsync($"/api/v1/protocols/{pid}/items/{itemId}/photos/{id2}");
        Assert.Equal(bytes2, await img2.Content.ReadAsByteArrayAsync());

        // DTO: defect.photoIds trägt beide.
        var proto = await client.GetFromJsonAsync<JsonElement>($"/api/v1/protocols/{pid}");
        Assert.Equal(2, proto.GetProperty("items")[0].GetProperty("defect").GetProperty("photoIds").GetArrayLength());

        // Ein Foto löschen ⇒ 204, Liste nur noch eins, gelöschtes ⇒ 404.
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/v1/protocols/{pid}/items/{itemId}/photos/{id1}")).StatusCode);
        var after = await client.GetFromJsonAsync<JsonElement>($"/api/v1/protocols/{pid}/items/{itemId}/photos");
        Assert.Equal(new[] { id2 }, after.GetProperty("photoIds").EnumerateArray().Select(e => e.GetGuid()).ToList());
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/v1/protocols/{pid}/items/{itemId}/photos/{id1}")).StatusCode);
    }

    [Fact]
    public async Task Foto_nach_Abschluss_ist_409_eingefroren()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "K", customerAbsent = false, completedOn = Today })).StatusCode);

        // Nach dem Freeze blockt der Foto-Trigger (025) den protocol_photo-INSERT ⇒ 409.
        using var resp = await client.PostAsync($"/api/v1/protocols/{pid}/items/{itemId}/photos",
            PhotoForm(new byte[] { 1, 2, 3 }));
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    // ---- ADR-0053 (⑤): Wartungs-Dokumentationsfotos, zuordenbar zu Teil ----

    private static MultipartFormDataContent PhotoForm(byte[] bytes, (string, string)[] fields)
    {
        var form = PhotoForm(bytes);
        foreach (var (k, v) in fields) form.Add(new StringContent(v), k);
        return form;
    }

    [Fact]
    public async Task Wartungsfoto_ohne_Teil_mit_Pruefpunkt_und_mit_freiem_Teil()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();
        var itemLabel = start.GetProperty("items")[0].GetProperty("label").GetString();

        async Task<Guid> Post(MultipartFormDataContent f) =>
            (await (await client.PostAsync($"/api/v1/protocols/{pid}/photos", f))
                .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("photoId").GetGuid();

        var pOhne = await Post(PhotoForm(new byte[] { 1, 2, 3 }));                                   // ohne Teil
        var pItem = await Post(PhotoForm(new byte[] { 4, 5 }, [("itemId", itemId.ToString())]));      // Prüfpunkt
        var pFrei = await Post(PhotoForm(new byte[] { 6 }, [("partLabel", "Umwälzpumpe UPS2")]));     // freies Teil

        var list = await client.GetFromJsonAsync<JsonElement>($"/api/v1/protocols/{pid}/photos");
        Assert.Equal(3, list.GetArrayLength());
        var byId = list.EnumerateArray().ToDictionary(e => e.GetProperty("id").GetGuid());

        // ohne Teil: itemId + partLabel null.
        Assert.True(byId[pOhne].GetProperty("itemId").ValueKind == JsonValueKind.Null);
        Assert.True(byId[pOhne].GetProperty("partLabel").ValueKind == JsonValueKind.Null);
        // an den Prüfpunkt: itemId + itemLabel gesetzt.
        Assert.Equal(itemId, byId[pItem].GetProperty("itemId").GetGuid());
        Assert.Equal(itemLabel, byId[pItem].GetProperty("itemLabel").GetString());
        // freies Teil.
        Assert.Equal("Umwälzpumpe UPS2", byId[pFrei].GetProperty("partLabel").GetString());

        // Bytes ausliefern.
        var img = await client.GetAsync($"/api/v1/protocols/{pid}/photos/{pOhne}");
        Assert.Equal(new byte[] { 1, 2, 3 }, await img.Content.ReadAsByteArrayAsync());

        // Löschen ⇒ 204, Liste nur noch zwei.
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/v1/protocols/{pid}/photos/{pItem}")).StatusCode);
        Assert.Equal(2,
            (await client.GetFromJsonAsync<JsonElement>($"/api/v1/protocols/{pid}/photos")).GetArrayLength());

        // Fremder Prüfpunkt ⇒ 404.
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsync($"/api/v1/protocols/{pid}/photos",
                PhotoForm(new byte[] { 7 }, [("itemId", Guid.NewGuid().ToString())]))).StatusCode);
    }

    [Fact]
    public async Task Wartungsfoto_nach_Abschluss_ist_409_eingefroren()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol", new { clientProtocolId = pid });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "K", customerAbsent = false, completedOn = Today })).StatusCode);

        // Wartungs-Foto (ohne Prüfpunkt) nach dem Freeze ⇒ Trigger via protocol_id ⇒ 409.
        using var resp = await client.PostAsync($"/api/v1/protocols/{pid}/photos", PhotoForm(new byte[] { 1 }));
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Start_instanziiert_Template_und_ist_idempotent()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var clientProtocolId = Guid.NewGuid();

        var create = await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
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
        var tasks = await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks?status=in_progress");
        Assert.Equal(1, tasks.GetArrayLength());

        // Idempotenz: gleiche Client-UUID ⇒ 200, dasselbe Protokoll
        var again = await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol", new { clientProtocolId });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(clientProtocolId,
            (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Abgesagte_Aufgabe_kann_nicht_beprotokolliert_werden()
    {
        // Der Protokollweg umging den Aufgaben-Lebenszyklus: Auf einer ABGESAGTEN Aufgabe ließ
        // sich ein Protokoll starten, und dessen Abschluss setzte sie ungefiltert auf „erledigt"
        // — samt plan.last_completed_on, was den gesamten Folgezyklus der Anlage verschiebt.
        // Die Oberfläche blendet den Start-Knopf nur für „erledigt" aus, abgesagte Aufgaben
        // trugen ihn weiter. Jetzt: 409 statt stiller Korruption.
        var (client, taskId) = await SeedGasthermeTask(TaskStatus.Cancelled);

        var resp = await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM protocol WHERE task_id = @t", ("t", taskId)));
    }

    [Fact]
    public async Task Nachtraeglich_abgesagte_Aufgabe_wird_vom_Abschluss_nicht_erledigt()
    {
        // Zweites Netz (nebenläufiger Fall): Der Entwurf existiert bereits, die Aufgabe wird
        // danach terminal. Der Abschluss darf sie NICHT auf „erledigt" ziehen.
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol", new { clientProtocolId = pid });
        await Fx.RawScalar("UPDATE maintenance_task SET status = 'cancelled' WHERE id = @t RETURNING id",
            ("t", taskId));

        var done = await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "K", customerAbsent = false, completedOn = Today });

        Assert.Equal(HttpStatusCode.Conflict, done.StatusCode);
        // Aufgabe bleibt abgesagt UND der Plan-Anker bleibt unberührt (kein Zyklus-Sprung).
        Assert.Equal("cancelled", await Fx.RawScalar(
            "SELECT status FROM maintenance_task WHERE id = @t", ("t", taskId)));
        Assert.Equal(DBNull.Value, await Fx.RawScalar(
            "SELECT last_completed_on FROM maintenance_plan p "
            + "JOIN maintenance_task t ON t.plan_id = p.id WHERE t.id = @t", ("t", taskId)));
    }

    [Fact]
    public async Task Zweiter_Start_mit_neuer_UUID_liefert_dasselbe_Protokoll()
    {
        // Zu EINER Wartung gehört GENAU EIN Protokoll. Vorher dedupte der Start nur über die
        // vom Client gelieferte UUID — eine Wiederholung mit frischer Id (Offline-Outbox nach
        // Neustart) legte ein ZWEITES an: zweiter „revisionssicherer" Nachweis, zweiter Satz
        // Mängel, erneut überschriebenes plan.last_completed_on.
        var (client, taskId) = await SeedGasthermeTask();
        var erste = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = Guid.NewGuid() })).Content.ReadFromJsonAsync<JsonElement>();

        var zweite = await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = Guid.NewGuid() });   // FRISCHE Id

        Assert.Equal(HttpStatusCode.OK, zweite.StatusCode);
        Assert.Equal(erste.GetProperty("id").GetGuid(),
            (await zweite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        Assert.Equal(1L, await Fx.RawScalar(
            "SELECT count(*) FROM protocol WHERE task_id = @t", ("t", taskId)));
    }

    [Fact]
    public async Task Get_und_Draft_Wiedereinstieg()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol", new { clientProtocolId = pid });

        // get
        var get = await client.GetAsync($"/api/v1/protocols/{pid}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/protocols/{Guid.NewGuid()}")).StatusCode);

        // Draft-Wiedereinstieg über die Aufgabe
        var draft = await client.GetFromJsonAsync<JsonElement>($"/api/v1/tasks/{taskId}/protocol-draft");
        Assert.Equal(pid, draft.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task PatchItem_idempotent_und_Messwert()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        // Ein measurement-Item (Abgasmessung CO2, Einheit %)
        var measItem = start.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("itemType").GetString() == "measurement");
        var itemId = measItem.GetProperty("id").GetGuid();

        var patch = await client.PatchAsync($"/api/v1/protocols/{pid}/items/{itemId}",
            JsonContent.Create(new { result = "ok", measuredValue = "9.4", note = "im Sollbereich" }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var patched = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", patched.GetProperty("result").GetString());
        Assert.Equal("9.4", patched.GetProperty("measuredValue").GetString());

        // Idempotent: gleicher Patch ⇒ gleicher Zustand
        var patch2 = await client.PatchAsync($"/api/v1/protocols/{pid}/items/{itemId}",
            JsonContent.Create(new { result = "ok", measuredValue = "9.4", note = "im Sollbereich" }));
        Assert.Equal("9.4",
            (await patch2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("measuredValue").GetString());

        // Unbekannter Prüfpunkt ⇒ 404
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsync(
            $"/api/v1/protocols/{pid}/items/{Guid.NewGuid()}",
            JsonContent.Create(new { result = "ok" }))).StatusCode);
    }

    [Fact]
    public async Task Complete_friert_ein_materialisiert_Defects_und_ist_idempotent()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var items = start.GetProperty("items").EnumerateArray().ToList();

        // Ein Prüfpunkt bekommt einen Mangel
        var defItemId = items[0].GetProperty("id").GetGuid();
        await client.PatchAsync($"/api/v1/protocols/{pid}/items/{defItemId}", JsonContent.Create(new
        {
            result = "defect",
            defect = new { description = "Wärmetauscher stark verrußt", severity = "high", repairRecommended = true },
        }));

        // complete mit Unterschrift
        var complete = await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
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
        var frozen = await client.PatchAsync($"/api/v1/protocols/{pid}/items/{defItemId}",
            JsonContent.Create(new { note = "zu spät" }));
        Assert.Equal(HttpStatusCode.Conflict, frozen.StatusCode);

        // complete erneut ⇒ lesend idempotent, KEIN zweites Defect
        var again = await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false, completedOn = Today });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1L, await Fx.RawScalar(
            "SELECT count(*) FROM defect WHERE protocol_id = @p", ("p", pid)));
    }

    [Fact]
    public async Task Revision_Endpunkt_rechnet_den_Nachweis_nach_und_meldet_Manipulation()
    {
        // Der content_hash wurde bisher nur geschrieben und angezeigt. Dieser Endpunkt ist
        // die Gegenprobe: er bildet ihn aus dem GESPEICHERTEN Inhalt neu — nach der am
        // Protokoll hinterlegten Regelfassung — und vergleicht.
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items").EnumerateArray().First().GetProperty("id").GetGuid();
        await client.PatchAsync($"/api/v1/protocols/{pid}/items/{itemId}",
            JsonContent.Create(new { result = "ok", note = "gereinigt" }));

        // Entwurf: noch nichts zu prüfen — und ausdrücklich KEIN Manipulationsbefund.
        var entwurf = await (await client.GetAsync($"/api/v1/protocols/{pid}/revision"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("notcompleted", entwurf.GetProperty("verdict").GetString());
        Assert.False(entwurf.GetProperty("valid").GetBoolean());

        await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false, completedOn = Today });

        var gueltig = await (await client.GetAsync($"/api/v1/protocols/{pid}/revision"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("valid", gueltig.GetProperty("verdict").GetString());
        Assert.True(gueltig.GetProperty("valid").GetBoolean());
        Assert.Equal(2, gueltig.GetProperty("version").GetInt32());
        Assert.Equal(gueltig.GetProperty("storedHash").GetString(),
            gueltig.GetProperty("computedHash").GetString());

        // Am Freeze-Trigger VORBEI ändern (Migration/Handbetrieb an der Datenbank).
        await Fx.RawExec("UPDATE protocol_item SET note = 'nicht gereinigt' WHERE id = @i",
            bypassTriggers: true, ("i", itemId));

        var manipuliert = await (await client.GetAsync($"/api/v1/protocols/{pid}/revision"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("mismatch", manipuliert.GetProperty("verdict").GetString());
        Assert.False(manipuliert.GetProperty("valid").GetBoolean());
        Assert.Contains("verändert", manipuliert.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Complete_ohne_Unterschrift_und_ohne_Abwesenheit_ist_422()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol", new { clientProtocolId = pid });

        var resp = await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = (string?)null, customerAbsent = false, completedOn = Today });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);

        // Kunde nicht anwesend ⇒ Abschluss erlaubt
        var absent = await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = (string?)null, customerAbsent = true, completedOn = Today });
        Assert.Equal(HttpStatusCode.OK, absent.StatusCode);
    }

    [Fact]
    public async Task Mangelfoto_ueberlebt_Abschluss_und_meldet_hasPhoto_in_Verkaufschancen()
    {
        // 025 (ADR-0022, 1→N): Foto BINÄR (Upload). Nach Abschluss hängt das Foto über
        // den geteilten Prüfpunkt (protocol_photo.protocol_item_id == defect.protocol_item_id)
        // am materialisierten Defect, und die Verkaufschancen-Liste meldet hasPhoto=true —
        // OHNE das Bild selbst in die Liste zu ziehen.
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();

        await client.PatchAsync($"/api/v1/protocols/{pid}/items/{itemId}", JsonContent.Create(new
        {
            result = "defect",
            defect = new { description = "Dichtung porös", severity = "medium", repairRecommended = true },
        }));
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsync($"/api/v1/protocols/{pid}/items/{itemId}/photos",
                PhotoForm(new byte[] { 5, 6, 7, 8 }))).StatusCode);

        // Nach Abschluss verweist der materialisierte Defect über protocol_item_id auf das Foto.
        await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false, completedOn = Today });
        Assert.Equal(1L, await Fx.RawScalar(
            "SELECT count(*) FROM protocol_photo ph JOIN defect d ON d.protocol_item_id = ph.protocol_item_id "
            + "WHERE d.protocol_id = @p", ("p", pid)));

        var chancen = await client.GetFromJsonAsync<JsonElement>("/api/v1/defects");
        var chance = chancen.EnumerateArray().Single(d => d.GetProperty("protocolId").GetGuid() == pid);
        Assert.True(chance.GetProperty("hasPhoto").GetBoolean());
    }

    [Fact]
    public async Task Complete_mit_Zukunfts_oder_fehlendem_Abschlussdatum_ist_422()
    {
        var (client, taskId) = await SeedGasthermeTask();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol", new { clientProtocolId = pid });
        var future = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)).ToString("yyyy-MM-dd");

        // Zukunftsdatum ⇒ 422 (completedOn fließt in die Folge-Fälligkeit).
        var futureResp = await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false, completedOn = future });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, futureResp.StatusCode);

        // Feld fehlt ⇒ default(0001-01-01) ⇒ 422 (nicht still auf Uraltdatum setzen).
        var missingResp = await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "Herr Petersen", customerAbsent = false });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missingResp.StatusCode);
    }
}
