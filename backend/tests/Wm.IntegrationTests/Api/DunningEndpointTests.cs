using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Crm;
using Wm.Infrastructure.Tenancy;

namespace Wm.IntegrationTests.Api;

/// <summary>Mahnwesen (ADR-0070) — manuelles, mehrstufiges Mahnen überfälliger Rechnungen:
/// jeder Aufruf eskaliert eine Stufe (Zahlungserinnerung → 1. Mahnung → 2. Mahnung) und setzt
/// die Mahngebühr (Zahlungserinnerung frei, danach je Stufe eine Gebühr). Testmodus leitet an
/// die Betriebsadresse um, das Rechnungs-PDF hängt an. Nicht gestellt / nicht überfällig ⇒ 409.</summary>
public sealed class DunningEndpointTests(PostgresFixture fx) : ApiTestBase(fx)
{

    // Zweitprüfung Etappe 0: Gegenstand dieser Klasse ist die FACHLOGIK (Mahnstufe, Gebühr,
    // offener Betrag, Empfängerwahl) — nicht das Rendern. Ohne Ersatz-Renderer hingen diese
    // Tests an einem echten Chromium und fielen auf dem GitHub-Runner aus (das waren die
    // roten CI-Tests). Das echte Rendern beweisen die PDF-Endpoint-Tests separat.
    protected override bool UseFakePdfRenderer => true;
    private async Task<Guid> SeedCustomer(Guid orgId, string? email)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        var c = new Customer { Id = Guid.NewGuid(), DisplayName = "Kunde", Email = email };
        await TestData.InTx(ctx, async () => { ctx.Add(c); await ctx.SaveChangesAsync(); });
        return c.Id;
    }

    private async Task ConfigureOrg(Guid orgId, string? email, bool testMode, int reminderFeeCents)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () => await ctx.Organizations
            .Where(o => o.Id == orgId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Email, email)
                .SetProperty(o => o.ExternalMailTestMode, testMode)
                .SetProperty(o => o.ReminderFeeCents, reminderFeeCents)));
    }

    /// <summary>Rechnung anlegen, eine Position setzen und stellen (dadurch entsteht die Fälligkeit).</summary>
    private static async Task<Guid> IssueInvoice(HttpClient client, Guid customerId)
    {
        var id = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await client.PutAsJsonAsync($"/api/v1/invoices/{id}", new
        {
            title = "Reparatur",
            lines = new[] { new { description = "Arbeit", quantity = 1m, unitPriceCents = 40000 } },
        });
        await client.PostAsJsonAsync($"/api/v1/invoices/{id}/status", new { status = "issued" });
        return id;
    }

    private async Task Backdate(Guid orgId, Guid invoiceId, DateOnly dueOn)
    {
        await using var ctx = Fx.CreateContext(new TenantContext { OrganizationId = orgId });
        await TestData.InTx(ctx, async () => await ctx.Invoices
            .Where(i => i.Id == invoiceId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.DueOn, dueOn)));
    }

    private static async Task<JsonElement> GetInvoice(HttpClient client, Guid id)
        => await (await client.GetAsync($"/api/v1/invoices/{id}")).Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Mahnstufen_eskalieren_und_setzen_die_Mahngebuehr()
    {
        var (client, orgId) = await RegisterAsync();
        await ConfigureOrg(orgId, "betrieb@test.de", testMode: true, reminderFeeCents: 500);
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var invId = await IssueInvoice(client, customerId);
        await Backdate(orgId, invId, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-10));

        var gross = (await GetInvoice(client, invId)).GetProperty("grossCents").GetInt64();

        // 1. Klick → Zahlungserinnerung (Stufe 1, gebührenfrei), im Testmodus an die Betriebsadresse.
        var marker1 = $"Erinnerung-{Guid.NewGuid():N}";
        var r1 = await client.PostAsJsonAsync($"/api/v1/invoices/{invId}/reminder",
            new { to = (string?)null, subject = marker1, body = "Bitte begleichen." });
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var b1 = await r1.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(b1.GetProperty("testMode").GetBoolean());
        Assert.Equal("betrieb@test.de", b1.GetProperty("sentTo").GetString());
        Assert.Equal(1, b1.GetProperty("level").GetInt32());
        Assert.Equal("Zahlungserinnerung", b1.GetProperty("stageLabel").GetString());
        Assert.Equal(0, b1.GetProperty("feeCents").GetInt32());
        Assert.Equal(gross, b1.GetProperty("totalCents").GetInt64());

        var mail1 = TestMailTransport.Sent.Single(m => m.Subject.Contains(marker1));
        Assert.Equal("betrieb@test.de", mail1.ToEmail);
        Assert.StartsWith("[TESTMODUS]", mail1.Subject);
        Assert.NotNull(mail1.AttachmentBytes);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(mail1.AttachmentBytes![..4]));

        var afterOne = await GetInvoice(client, invId);
        Assert.Equal(1, afterOne.GetProperty("reminderLevel").GetInt32());
        Assert.Equal(0, afterOne.GetProperty("reminderFeeCents").GetInt32());

        // 2. Klick → 1. Mahnung (Stufe 2, Mahngebühr 500), Gesamt = Rechnung + Gebühr.
        var marker2 = $"Mahnung-{Guid.NewGuid():N}";
        var r2 = await client.PostAsJsonAsync($"/api/v1/invoices/{invId}/reminder",
            new { to = (string?)null, subject = marker2, body = "Zweite Aufforderung." });
        var b2 = await r2.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, b2.GetProperty("level").GetInt32());
        Assert.Equal("1. Mahnung", b2.GetProperty("stageLabel").GetString());
        Assert.Equal(500, b2.GetProperty("feeCents").GetInt32());
        Assert.Equal(gross + 500, b2.GetProperty("totalCents").GetInt64());

        var afterTwo = await GetInvoice(client, invId);
        Assert.Equal(2, afterTwo.GetProperty("reminderLevel").GetInt32());
        Assert.Equal(500, afterTwo.GetProperty("reminderFeeCents").GetInt32());
    }

    [Fact]
    public async Task Sammel_Mahnung_mahnt_alle_ueberfaelligen_und_laesst_andere_unberuehrt()
    {
        var (client, orgId) = await RegisterAsync();
        await ConfigureOrg(orgId, "betrieb@test.de", testMode: true, reminderFeeCents: 500);
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var overdue1 = await IssueInvoice(client, customerId);
        await Backdate(orgId, overdue1, today.AddDays(-10));
        var overdue2 = await IssueInvoice(client, customerId);
        await Backdate(orgId, overdue2, today.AddDays(-3));
        var notOverdue = await IssueInvoice(client, customerId);   // Fälligkeit in der Zukunft

        var s = await (await client.PostAsync("/api/v1/invoices/reminders/run", null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, s.GetProperty("total").GetInt32());
        Assert.Equal(2, s.GetProperty("redirectedTestMode").GetInt32());   // Testmodus ⇒ an die Betriebsadresse
        Assert.Equal(0, s.GetProperty("noRecipient").GetInt32());
        Assert.Equal(0, s.GetProperty("failed").GetInt32());

        // Beide überfälligen sind jetzt Stufe 1 (Zahlungserinnerung), die nicht-überfällige unberührt.
        Assert.Equal(1, (await GetInvoice(client, overdue1)).GetProperty("reminderLevel").GetInt32());
        Assert.Equal(1, (await GetInvoice(client, overdue2)).GetProperty("reminderLevel").GetInt32());
        Assert.Equal(0, (await GetInvoice(client, notOverdue)).GetProperty("reminderLevel").GetInt32());
        // Jede Mahnung liegt als PDF-Mail an der Betriebsadresse vor.
        Assert.True(TestMailTransport.Sent.Count(m => m.ToEmail == "betrieb@test.de") >= 2);
    }

    [Fact]
    public async Task Sammel_Mahnung_eskaliert_bei_Wiederholung_am_selben_Tag_NICHT()
    {
        // Review-Fix F7: zweimaliges Auslösen am selben Tag darf die Stufe nicht weiter hochtreiben.
        var (client, orgId) = await RegisterAsync();
        await ConfigureOrg(orgId, "betrieb@test.de", testMode: true, reminderFeeCents: 500);
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var overdue = await IssueInvoice(client, customerId);
        await Backdate(orgId, overdue, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-10));

        var s1 = await (await client.PostAsync("/api/v1/invoices/reminders/run", null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, s1.GetProperty("total").GetInt32());
        Assert.Equal(1, (await GetInvoice(client, overdue)).GetProperty("reminderLevel").GetInt32());

        // Zweiter Lauf am selben Tag ⇒ nichts fällig (Kadenz-Schutz), Stufe bleibt 1.
        var s2 = await (await client.PostAsync("/api/v1/invoices/reminders/run", null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, s2.GetProperty("total").GetInt32());
        Assert.Equal(1, (await GetInvoice(client, overdue)).GetProperty("reminderLevel").GetInt32());
    }

    [Fact]
    public async Task Nicht_ueberfaellige_Rechnung_kann_nicht_gemahnt_werden()
    {
        var (client, orgId) = await RegisterAsync();
        await ConfigureOrg(orgId, "betrieb@test.de", testMode: true, reminderFeeCents: 500);
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var invId = await IssueInvoice(client, customerId);   // Fälligkeit liegt in der Zukunft

        var resp = await client.PostAsJsonAsync($"/api/v1/invoices/{invId}/reminder",
            new { to = "kunde@test.de", subject = "Erinnerung", body = "Text" });
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Entwurf_kann_nicht_gemahnt_werden()
    {
        var (client, orgId) = await RegisterAsync();
        await ConfigureOrg(orgId, "betrieb@test.de", testMode: true, reminderFeeCents: 500);
        var customerId = await SeedCustomer(orgId, "kunde@test.de");
        var id = (await (await client.PostAsJsonAsync("/api/v1/invoices", new { customerId }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var resp = await client.PostAsJsonAsync($"/api/v1/invoices/{id}/reminder",
            new { to = "kunde@test.de", subject = "Erinnerung", body = "Text" });
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }
}
