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
/// ADR-0025 (DSGVO-Anonymisierung, Migration 026): POST /customers/{id}/anonymize
/// überschreibt/entfernt ALLE PII des Kunden unwiederbringlich — auch in einem
/// ABGESCHLOSSENEN (eingefrorenen) Protokoll (Unterschrift, Foto, Freitext) — ohne
/// die Struktur/Revisionssicherheit zu brechen: der Freeze gilt danach WEITER.
/// </summary>
public sealed class GdprAnonymizeTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");
    private const string Sig = "data:image/png;base64,iVBORw0KGgo=";

    private async Task<(HttpClient Client, Guid CustomerId, Guid TaskId)> Seed()
    {
        var (client, orgId) = await RegisterAsync();
        var catId = (Guid)(await Fx.RawScalar(
            "SELECT id FROM asset_category WHERE name = @n AND organization_id IS NULL",
            ("n", "Gastherme / Gas-Brennwertgerät")))!;
        var customer = new Customer
        {
            Id = Guid.NewGuid(), DisplayName = "Max Mustermann", Email = "max@example.de",
            Phone = "+49 40 12345", Street = "Musterweg 1", City = "Hamburg", Notes = "VIP-Kunde",
        };
        var property = new Property
        {
            Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Filiale",
            Street = "Musterweg 1", City = "Hamburg", AccessNotes = "Schlüssel bei Frau Müller",
        };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Therme", AssetCategoryId = catId };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Scheduled,
            DueFrom = new DateOnly(2027, 7, 1), DueUntil = new DateOnly(2027, 7, 31),
        };
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task);
            await ctx.SaveChangesAsync();
        });
        return (client, customer.Id, task.Id);
    }

    // RawScalar liefert für SQL-NULL DBNull.Value (nicht C#-null) zurück.
    private static void AssertDbNull(object? v) => Assert.True(v is null or DBNull, $"Erwartet NULL, war: {v}");

    private static MultipartFormDataContent PhotoForm()
    {
        var form = new MultipartFormDataContent();
        var fc = new ByteArrayContent([1, 2, 3, 4]);
        fc.Headers.ContentType = new("image/jpeg");
        form.Add(fc, "file", "m.jpg");
        return form;
    }

    [Fact]
    public async Task Anonymize_entfernt_PII_auch_im_eingefrorenen_Protokoll_und_der_Freeze_gilt_weiter()
    {
        var (client, customerId, taskId) = await Seed();
        var pid = Guid.NewGuid();
        var start = await (await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol",
            new { clientProtocolId = pid })).Content.ReadFromJsonAsync<JsonElement>();
        var itemId = start.GetProperty("items")[0].GetProperty("id").GetGuid();

        await client.PatchAsync($"/api/v1/protocols/{pid}/items/{itemId}", JsonContent.Create(new
        {
            result = "defect",
            defect = new { description = "Riss bei Familie Mustermann", severity = "high", repairRecommended = true },
        }));
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsync($"/api/v1/protocols/{pid}/items/{itemId}/photos", PhotoForm())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "Max Mustermann", customerAbsent = false, completedOn = Today, signatureDataUrl = Sig })).StatusCode);

        // --- Anonymisieren (admin) ---
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsync($"/api/v1/customers/{customerId}/anonymize", null)).StatusCode);

        // Kunde: PII weg, Soft-Delete gesetzt.
        Assert.Equal("Gelöschter Kunde", await Fx.RawScalar("SELECT display_name FROM customer WHERE id=@p", ("p", customerId)));
        AssertDbNull(await Fx.RawScalar("SELECT email::text FROM customer WHERE id=@p", ("p", customerId)));
        Assert.NotNull(await Fx.RawScalar("SELECT deleted_at FROM customer WHERE id=@p", ("p", customerId)));
        // Objekt: Adresse + Zugangswissen weg.
        AssertDbNull(await Fx.RawScalar("SELECT access_notes FROM property WHERE customer_id=@p", ("p", customerId)));
        // Eingefrorenes Protokoll: Unterschrift weg, Foto weg, Mangel-Freitext maskiert.
        AssertDbNull(await Fx.RawScalar("SELECT signature_data_url FROM protocol WHERE id=@p", ("p", pid)));
        AssertDbNull(await Fx.RawScalar("SELECT signer_name FROM protocol WHERE id=@p", ("p", pid)));
        Assert.Equal(0L, await Fx.RawScalar("SELECT count(*) FROM protocol_photo WHERE protocol_item_id=@i", ("i", itemId)));
        Assert.Equal("(anonymisiert)", await Fx.RawScalar("SELECT description FROM defect WHERE protocol_id=@p", ("p", pid)));
        // Protokoll ist WEITER abgeschlossen …
        Assert.Equal("completed", await Fx.RawScalar("SELECT status FROM protocol WHERE id=@p", ("p", pid)));
        // … und der Freeze gilt weiter: ein normaler App-Schreibversuch ⇒ 409.
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsync($"/api/v1/protocols/{pid}/items/{itemId}",
            JsonContent.Create(new { note = "nachträglich" }))).StatusCode);

        // Migration 066: Die Löschung hat den Inhalt entfernt — der Revisionsnachweis kann
        // danach unmöglich noch passen. Er darf das aber NICHT als Manipulation melden:
        // hier wurde nichts gefälscht, hier wurde Recht durchgesetzt.
        Assert.NotNull(await Fx.RawScalar("SELECT anonymized_at FROM protocol WHERE id=@p", ("p", pid)));
        var revision = await client.GetFromJsonAsync<JsonElement>($"/api/v1/protocols/{pid}/revision");
        Assert.Equal("anonymized", revision.GetProperty("verdict").GetString());
        Assert.False(revision.GetProperty("valid").GetBoolean());
        Assert.Contains("DSGVO", revision.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Anonymize_fremder_Org_ist_404()
    {
        var (_, customerId, _) = await Seed();
        var other = await RegisterClientAsync();   // andere Org (eigener Admin)
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.PostAsync($"/api/v1/customers/{customerId}/anonymize", null)).StatusCode);
    }

    [Fact]
    public async Task Anonymize_redigiert_kundenbezogene_Audit_Freitexte_und_bleibt_append_only()
    {
        var (client, customerId, taskId) = await Seed();
        var pid = Guid.NewGuid();
        await client.PostAsJsonAsync($"/api/v1/tasks/{taskId}/protocol", new { clientProtocolId = pid });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/protocols/{pid}/complete",
            new { signerName = "Max Mustermann", customerAbsent = false, completedOn = Today, signatureDataUrl = Sig })).StatusCode);

        // Historische Audit-Zeile MIT PII im Freitext simulieren (vor ADR-0030 möglich):
        // eine für DIESES Protokoll, eine für eine FREMDE Aufgabe (Kontrolle, gleiche Org).
        var pii = (long)(await Fx.RawScalar(
            "INSERT INTO audit_log (organization_id, entity, entity_id, action, summary) " +
            "SELECT organization_id, 'protocol', id::text, 'update', 'unterschrieben von Max Mustermann' " +
            "FROM protocol WHERE id=@p RETURNING id", ("p", pid)))!;
        var kontrolle = (long)(await Fx.RawScalar(
            "INSERT INTO audit_log (organization_id, entity, entity_id, action, summary) " +
            "SELECT organization_id, 'protocol', @fremd, 'update', 'unbeteiligter Freitext' " +
            "FROM protocol WHERE id=@p RETURNING id", ("p", pid), ("fremd", Guid.NewGuid().ToString())))!;

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsync($"/api/v1/customers/{customerId}/anonymize", null)).StatusCode);

        // Kundenbezogene Zeile: Freitext redigiert; Kontrollzeile unangetastet.
        Assert.Equal("(im Rahmen der DSGVO-Löschung entfernt)",
            await Fx.RawScalar("SELECT summary FROM audit_log WHERE id=@i", ("i", pii)));
        Assert.Equal("unbeteiligter Freitext",
            await Fx.RawScalar("SELECT summary FROM audit_log WHERE id=@i", ("i", kontrolle)));
        // Struktur der redigierten Zeile bleibt (wer/was/wann) — nur der Freitext ging.
        Assert.Equal("protocol", await Fx.RawScalar("SELECT entity FROM audit_log WHERE id=@i", ("i", pii)));
        // (Dass die App-Rolle wm_app das Audit-Log weiterhin NICHT ändern kann, prüft
        //  der SQL-Test gdpr_anonymize_test.sql G5 direkt als wm_app.)
    }
}
