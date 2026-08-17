using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Repositories;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests.Api;

/// <summary>
/// CC-1 — Konto→Person-Mapping (ADR-IDENTITY/A1 ACCEPTED, Migration 067).
///
/// Geprüft wird die Testpflicht des Arbeitspakets: R3-Eindeutigkeit, Idempotenz,
/// „ungemappt bleibt ungemappt", Korrektur ohne Historienfälschung, Mandantentrennung
/// und — besonders wichtig — dass ein Mapping WEDER Rolle NOCH Berechtigung NOCH
/// Assignment erzeugt und das bestehende <c>assigned_user_id</c>-Verhalten unberührt
/// bleibt.
/// </summary>
public sealed class PersonMappingTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private const string Basis = "/api/v1/identity";

    private async Task<Guid> SeedTechniker(Guid orgId, string name)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        await using var ctx = Fx.CreateContext(tenant);
        var u = new AppUser
        {
            Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@cc1.test",
            DisplayName = name, Role = UserRole.Technician,
        };
        await TestData.InTx(ctx, async () => { ctx.Add(u); await ctx.SaveChangesAsync(); });
        return u.Id;
    }

    private static object Anfrage(Guid appUserId, string personRef,
        string evidence = "admin_validation", string? note = null)
        => new { appUserId, canonicalPersonRef = personRef, evidenceKind = evidence, note };

    [Fact]
    public async Task Ungemapptes_Konto_bleibt_voll_funktionsfaehig_und_wird_als_ungemappt_geführt()
    {
        // „Ungemappt ist ein GÜLTIGER Zustand, kein Defekt" (A1 §5). Der Endpunkt
        // antwortet deshalb 200 mit resolved=false — NICHT 404. Ein 404 verleitete
        // Aufrufer dazu, es als Fehler zu behandeln und eine Person zu raten.
        var (client, orgId) = await RegisterAsync();
        var konto = await SeedTechniker(orgId, "Ungemappt");

        var aufl = await client.GetFromJsonAsync<JsonElement>($"{Basis}/mappings/resolve/{konto}");
        Assert.False(aufl.GetProperty("resolved").GetBoolean());
        Assert.Equal(JsonValueKind.Null, aufl.GetProperty("canonicalPersonRef").ValueKind);

        var offen = await client.GetFromJsonAsync<JsonElement>($"{Basis}/unmapped");
        Assert.Contains(offen.EnumerateArray(), e => e.GetProperty("appUserId").GetGuid() == konto);

        // Und das Konto bleibt normal benutzbar: es ist weiter zuweisbar (Technikerliste).
        var techs = await client.GetFromJsonAsync<JsonElement>("/api/v1/technicians");
        Assert.Contains(techs.EnumerateArray(), e => e.GetProperty("id").GetGuid() == konto);
    }

    [Fact]
    public async Task Ausdrueckliches_Mapping_ist_idempotent_und_erzeugt_keinen_zweiten_Datensatz()
    {
        // CC-1-Testpflicht: „genau ein Mappingdatensatz je Quellentität (R3)" und
        // „Wiederholung erzeugt keinen zweiten".
        var (client, orgId) = await RegisterAsync();
        var konto = await SeedTechniker(orgId, "Frau Ahrens");

        var erst = await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(konto, "person:P-1"));
        Assert.Equal(HttpStatusCode.OK, erst.StatusCode);
        var m1 = await erst.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(m1.GetProperty("isCurrent").GetBoolean());
        Assert.Equal("wartungsmanager", m1.GetProperty("sourceSystem").GetString());

        // Dieselbe Zuordnung erneut ⇒ derselbe Datensatz, kein zweiter.
        var wieder = await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(konto, "person:P-1"));
        Assert.Equal(HttpStatusCode.OK, wieder.StatusCode);
        Assert.Equal(m1.GetProperty("id").GetGuid(),
            (await wieder.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());

        var bestand = await client.GetFromJsonAsync<JsonElement>($"{Basis}/mappings?appUserId={konto}");
        Assert.Equal(1, bestand.GetArrayLength());

        // Nach dem Mapping ist das Konto nicht mehr in der Liste der ungemappten.
        var offen = await client.GetFromJsonAsync<JsonElement>($"{Basis}/unmapped");
        Assert.DoesNotContain(offen.EnumerateArray(), e => e.GetProperty("appUserId").GetGuid() == konto);
    }

    [Fact]
    public async Task Zweite_Person_auf_dasselbe_Konto_wird_abgelehnt()
    {
        // WM-IDMAP §23 Fall 7 — ausdrücklich unzulässig. Wichtig ist, dass NICHT
        // stillschweigend umgehängt wird: das wäre eine Historienfälschung.
        var (client, orgId) = await RegisterAsync();
        var konto = await SeedTechniker(orgId, "Herr Böttcher");
        await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(konto, "person:P-1"));

        var konflikt = await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(konto, "person:P-2"));
        Assert.Equal(HttpStatusCode.Conflict, konflikt.StatusCode);

        // Der bestehende Stand ist unverändert — nichts wurde umgehängt.
        var aufl = await client.GetFromJsonAsync<JsonElement>($"{Basis}/mappings/resolve/{konto}");
        Assert.Equal("person:P-1", aufl.GetProperty("canonicalPersonRef").GetString());
    }

    [Fact]
    public async Task Eine_Person_darf_mehrere_Konten_haben()
    {
        // Kardinalität Person → Konten 0..n (DEC-540/590). Das ist genau der Fall, den
        // AA-G4 adressiert: zwei Konten derselben Person erfüllen kein Vier-Augen-Prinzip.
        var (client, orgId) = await RegisterAsync();
        var (a, b) = (await SeedTechniker(orgId, "Konto A"), await SeedTechniker(orgId, "Konto B"));

        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(a, "person:SELBE"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(b, "person:SELBE"))).StatusCode);

        var bestand = await client.GetFromJsonAsync<JsonElement>($"{Basis}/mappings?onlyCurrent=true");
        Assert.Equal(2, bestand.EnumerateArray()
            .Count(e => e.GetProperty("canonicalPersonRef").GetString() == "person:SELBE"));
    }

    [Fact]
    public async Task Korrektur_erhaelt_die_Historie_und_deutet_die_Vergangenheit_nicht_um()
    {
        // DER Kern von DEC-590: „damaliger Wissensstand und heutige Auflösung bleiben
        // getrennt". Eine Korrektur darf die Vergangenheit NICHT umschreiben.
        var (client, orgId) = await RegisterAsync();
        var konto = await SeedTechniker(orgId, "Frau Cordes");
        var erst = await (await client.PostAsJsonAsync($"{Basis}/mappings",
            Anfrage(konto, "person:FALSCH"))).Content.ReadFromJsonAsync<JsonElement>();
        var altId = erst.GetProperty("id").GetGuid();
        var zeitpunktDamals = DateTimeOffset.UtcNow;

        await Task.Delay(1100);   // sichtbarer Zeitabstand für die Damals-Abfrage

        var korr = await client.PostAsJsonAsync($"{Basis}/mappings/{altId}/correct",
            new { canonicalPersonRef = "person:RICHTIG", evidenceKind = "admin_validation",
                  note = "nach Klärung" });
        Assert.Equal(HttpStatusCode.OK, korr.StatusCode);
        var neu = await korr.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(altId, neu.GetProperty("supersedesId").GetGuid());

        // HEUTE: die korrigierte Person.
        var heute = await client.GetFromJsonAsync<JsonElement>($"{Basis}/mappings/resolve/{konto}");
        Assert.Equal("person:RICHTIG", heute.GetProperty("canonicalPersonRef").GetString());

        // DAMALS: weiterhin der damalige Stand — NICHT rückwirkend überschrieben.
        var damals = await client.GetFromJsonAsync<JsonElement>(
            $"{Basis}/mappings/resolve/{konto}?at={Uri.EscapeDataString(zeitpunktDamals.ToString("o"))}");
        Assert.Equal("person:FALSCH", damals.GetProperty("canonicalPersonRef").GetString());

        // Beide Stände bleiben im Bestand; der alte ist abgeschlossen, nicht gelöscht.
        var bestand = await client.GetFromJsonAsync<JsonElement>($"{Basis}/mappings?appUserId={konto}");
        Assert.Equal(2, bestand.GetArrayLength());
        var alt = bestand.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == altId);
        Assert.Equal("person:FALSCH", alt.GetProperty("canonicalPersonRef").GetString());
        Assert.False(alt.GetProperty("isCurrent").GetBoolean());
        Assert.Equal(JsonValueKind.String, alt.GetProperty("validTo").ValueKind);
    }

    [Fact]
    public async Task Mapping_erzeugt_keine_Rolle_keine_Berechtigung_und_kein_Assignment()
    {
        // DEC-590 / RI-2 — die wichtigste Nicht-Wirkung des ganzen Pakets.
        var (client, orgId) = await RegisterAsync();
        var konto = await SeedTechniker(orgId, "Herr Deters");
        await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(konto, "person:P-9"));

        // Rolle unverändert …
        Assert.Equal("technician", await Fx.RawScalar(
            "SELECT role FROM app_user WHERE id = @i", ("i", konto)));
        // … keine Zuweisung entstanden …
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM maintenance_task WHERE assigned_user_id = @i", ("i", konto)));
        // … und der Personbezug taucht in KEINER Fachtabelle auf (keine zweite
        // Personenwahrheit, keine Profildaten ausserhalb des Mappings).
        Assert.Equal(0L, await Fx.RawScalar(
            "SELECT count(*) FROM app_user WHERE display_name = 'person:P-9'"));
    }

    [Fact]
    public async Task Bestehendes_assigned_user_id_Verhalten_bleibt_unveraendert()
    {
        // CC-1 darf `assigned_user_id` nicht umdeuten. Eine Zuweisung funktioniert
        // weiterhin OHNE Mapping, und ein Mapping ändert sie nicht.
        var (client, orgId) = await RegisterAsync();
        var konto = await SeedTechniker(orgId, "Frau Ehlers");
        var tenant = new TenantContext { OrganizationId = orgId };
        Guid taskId;
        await using (var ctx = Fx.CreateContext(tenant))
        {
            var customer = new Wm.Domain.Crm.Customer { Id = Guid.NewGuid(), DisplayName = "K" };
            var property = new Wm.Domain.Crm.Property
            { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "O" };
            var asset = new Wm.Domain.Assets.Asset
            { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "A" };
            var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
            var task = new MaintenanceTask
            {
                Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Due,
                DueFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(1),
                DueUntil = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(1).AddDays(20),
            };
            taskId = task.Id;
            await TestData.InTx(ctx, async () =>
            {
                ctx.AddRange(customer, property, asset, plan, task);
                await ctx.SaveChangesAsync();
            });
        }

        // Zuweisung OHNE jedes Mapping — muss ganz normal gehen.
        var zu = await client.PostAsJsonAsync("/api/v1/tasks/bulk-assign",
            new { taskIds = new[] { taskId }, technicianId = konto });
        Assert.Equal(HttpStatusCode.OK, zu.StatusCode);
        Assert.Equal(konto, await Fx.RawScalar(
            "SELECT assigned_user_id FROM maintenance_task WHERE id = @i", ("i", taskId)));

        // Mapping danach ⇒ die Zuweisung bleibt unangetastet.
        await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(konto, "person:P-7"));
        Assert.Equal(konto, await Fx.RawScalar(
            "SELECT assigned_user_id FROM maintenance_task WHERE id = @i", ("i", taskId)));
    }

    [Fact]
    public async Task Fremde_Organisation_kann_Mapping_weder_sehen_noch_anlegen()
    {
        // Mandantentrennung + IDOR. „Identitätsgleichheit erzeugt keinen
        // organisationsübergreifenden Zugriff" (WM-IDMAP §21).
        var (clientA, orgA) = await RegisterAsync();
        var kontoA = await SeedTechniker(orgA, "A-Konto");
        await clientA.PostAsJsonAsync($"{Basis}/mappings", Anfrage(kontoA, "person:GEHEIM"));

        var (clientB, _) = await RegisterAsync();
        // B sieht den Bestand von A nicht.
        Assert.Equal(0,
            (await clientB.GetFromJsonAsync<JsonElement>($"{Basis}/mappings")).GetArrayLength());
        // B kann A's Konto auch nicht auflösen …
        Assert.False((await clientB.GetFromJsonAsync<JsonElement>(
            $"{Basis}/mappings/resolve/{kontoA}")).GetProperty("resolved").GetBoolean());
        // … und kein Mapping darauf anlegen (Konto ist für B nicht existent ⇒ 404).
        Assert.Equal(HttpStatusCode.NotFound,
            (await clientB.PostAsJsonAsync($"{Basis}/mappings", Anfrage(kontoA, "person:UEBERNAHME"))).StatusCode);
    }

    [Fact]
    public async Task Nicht_Admins_kommen_nicht_an_die_Mapping_Endpunkte()
    {
        // Eine Mappingzuordnung ist eine Identitätsentscheidung mit datenschutz-
        // rechtlicher Wirkung — sie gehört nicht in die Tagesbedienung des Büros.
        var admin = await RegisterClientAsync();
        var email = $"buero-{Guid.NewGuid():N}@test.de";
        await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Büro", role = "office", password = "buero-123456" });
        var buero = Factory.CreateClient();
        var token = (await (await buero.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = "buero-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        buero.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden, (await buero.GetAsync($"{Basis}/mappings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await buero.GetAsync($"{Basis}/unmapped")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await buero.PostAsJsonAsync($"{Basis}/mappings",
            Anfrage(Guid.NewGuid(), "person:X"))).StatusCode);
    }

    [Fact]
    public async Task API_weist_unvollstaendige_und_geratene_Zuordnungen_ab()
    {
        var (client, orgId) = await RegisterAsync();
        var konto = await SeedTechniker(orgId, "Frau Focken");

        // Keine Personreferenz ⇒ 422. Es wird ausdrücklich NICHT gesucht.
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync($"{Basis}/mappings",
                new { appUserId = konto, canonicalPersonRef = "", evidenceKind = "admin_validation" })).StatusCode);
        // Unbekannte Belastbarkeitsart ⇒ 422. Insbesondere gibt es KEINE Art „email",
        // „name" oder „similarity" — heuristisches Matching ist verboten (DEC-590).
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(konto, "person:P", "email"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(konto, "person:P", "similarity"))).StatusCode);
        // Unbekanntes Konto ⇒ 404 (kein Mapping auf erfundene Ids).
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync($"{Basis}/mappings", Anfrage(Guid.NewGuid(), "person:P"))).StatusCode);
    }

    [Fact]
    public async Task Mappingstand_ist_append_only_auch_gegen_direkten_Datenbankzugriff()
    {
        // Die Zusicherung darf nicht nur im Repository stehen: bei zwei gleichzeitigen
        // Anfragen oder einem Zugriff von Hand muss die Datenbank halten (Trigger 067).
        var (client, orgId) = await RegisterAsync();
        var konto = await SeedTechniker(orgId, "Herr Gerdes");
        var m = await (await client.PostAsJsonAsync($"{Basis}/mappings",
            Anfrage(konto, "person:UNVERAENDERLICH"))).Content.ReadFromJsonAsync<JsonElement>();
        var id = m.GetProperty("id").GetGuid();

        var ex = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => Fx.RawExec(
            "UPDATE person_mapping SET canonical_person_ref = 'person:GEFAELSCHT' WHERE id = @i",
            ("i", id)));
        Assert.Contains("unveraenderlich", ex.MessageText);

        Assert.Equal("person:UNVERAENDERLICH", await Fx.RawScalar(
            "SELECT canonical_person_ref FROM person_mapping WHERE id = @i", ("i", id)));
    }
}
