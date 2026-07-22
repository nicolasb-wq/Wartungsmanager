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
/// Block-3 — POST /api/v1/jobs/run-reminders: Erinnerungslauf auf Knopfdruck, NUR für
/// die eigene Org (RLS), admin-only. Beweist Plan→Send end-to-end über die echte
/// API-Pipeline (Testmodus-Umleitung greift). Der SMTP-Transport ist im Test
/// neutralisiert (LoggingMailTransport, siehe WmApiFactory) — die Zählung kommt
/// aus dem Notification-Journal, der reale SMTP-Weg aus SmtpMailTransportTests.
/// </summary>
public sealed class JobEndpointsTests(PostgresFixture fx) : ApiTestBase(fx)
{
    private async Task SeedReminderCandidate(Guid orgId)
    {
        var tenant = new TenantContext { OrganizationId = orgId };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var due = today.AddDays(7);   // im Vorlauffenster (Lead-Default 14)
        await using var ctx = fx.CreateContext(tenant);
        var customer = new Customer
        {
            Id = Guid.NewGuid(), DisplayName = "Kunde mit Consent",
            Email = "kunde@example.de", EmailConsent = true, EmailConsentAt = DateTimeOffset.UtcNow,
        };
        var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt" };
        var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme" };
        var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Due,
            DueFrom = due, DueUntil = due.AddDays(20),
        };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(customer, property, asset, plan, task);
            await ctx.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task Admin_loest_Erinnerungslauf_aus_Testmodus_leitet_um()
    {
        var (admin, orgId) = await RegisterAsync();
        await SeedReminderCandidate(orgId);

        var resp = await admin.PostAsync("/api/v1/jobs/run-reminders", null);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var dto = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, dto.GetProperty("planned").GetInt32());
        // Testmodus AN (Default): Umleitung an die Betriebsadresse, kein echter Kundenversand.
        Assert.Equal(1, dto.GetProperty("redirected").GetInt32());
        Assert.Equal(0, dto.GetProperty("sent").GetInt32());
        Assert.Equal(0, dto.GetProperty("blocked").GetInt32());

        // Journal: genau eine externe, versandte Notification an die Betriebsadresse.
        var status = await fx.RawScalar(
            "SELECT status FROM notification WHERE organization_id = @o AND is_external", ("o", orgId));
        Assert.Equal("sent", status);

        // Zweiter Lauf ist idempotent: nichts Neues zu planen/senden.
        var again = await (await admin.PostAsync("/api/v1/jobs/run-reminders", null))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, again.GetProperty("planned").GetInt32());
        Assert.Equal(0, again.GetProperty("redirected").GetInt32());
    }

    [Fact]
    public async Task Admin_sieht_Digest_Vorschau_ohne_Versand()
    {
        var (admin, orgId) = await RegisterAsync();
        // Digest-Empfänger = Org-Adresse; Registrierung setzt sie nicht → hier setzen.
        await Fx.RawScalar("UPDATE organization SET email = @e WHERE id = @o RETURNING 1",
            ("e", "chef@shk-test.de"), ("o", orgId));

        var tenant = new TenantContext { OrganizationId = orgId };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await using (var ctx = Fx.CreateContext(tenant))
        {
            // Eine ÜBERFÄLLIGE Aufgabe (due_until < heute, offen) + ein zur Aufbewahrung
            // fälliger Kunde (vor 11 J. soft-gelöscht, noch nicht anonymisiert).
            var customer = new Customer { Id = Guid.NewGuid(), DisplayName = "Alt Gelöscht",
                DeletedAt = DateTimeOffset.UtcNow.AddYears(-11) };
            var property = new Property { Id = Guid.NewGuid(), CustomerId = customer.Id, Label = "Objekt" };
            var asset = new Asset { Id = Guid.NewGuid(), PropertyId = property.Id, Label = "Gastherme" };
            var plan = new MaintenancePlan { Id = Guid.NewGuid(), AssetId = asset.Id, IntervalMonths = 12 };
            var task = new MaintenanceTask { Id = Guid.NewGuid(), PlanId = plan.Id, Status = TaskStatus.Due,
                DueFrom = today.AddDays(-40), DueUntil = today.AddDays(-10) };
            await TestData.InTx(ctx, async () =>
            {
                ctx.AddRange(customer, property, asset, plan, task);
                await ctx.SaveChangesAsync();
            });
        }

        var resp = await admin.PostAsync("/api/v1/jobs/weekly-digest/preview", null);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var dto = await resp.Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(dto.GetProperty("overdue").GetInt32() >= 1, "überfällige Aufgabe gezählt");
        Assert.Equal(1, dto.GetProperty("retentionDue").GetInt32());   // ein fälliger Kunde
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("skippedReason").ValueKind);
        Assert.Contains("überfällig", dto.GetProperty("subject").GetString()!);
        var body = dto.GetProperty("body").GetString()!;
        Assert.Contains("ÜBERFÄLLIG", body);
        Assert.Contains("Datenaufbewahrung", body);                    // Retention-Zeile (ADR-0041)

        // Vorschau hat NICHTS gesendet: kein Digest-Journal (Digest nutzt kein notification-Table),
        // und ein Reminder-Lauf wäre separat — hier reicht: die Vorschau ist read-only.
    }

    [Fact]
    public async Task Nicht_Admin_darf_keine_Digest_Vorschau()
    {
        var admin = await RegisterClientAsync();
        var email = $"tech-{Guid.NewGuid():N}@test.de";
        await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Tech", role = "technician", password = "geheim-123456" });
        var tech = Factory.CreateClient();
        var token = (await (await tech.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = "geheim-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        tech.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PostAsync("/api/v1/jobs/weekly-digest/preview", null)).StatusCode);
    }

    [Fact]
    public async Task Nicht_Admin_darf_den_Lauf_nicht_ausloesen()
    {
        var admin = await RegisterClientAsync();
        var email = $"tech-{Guid.NewGuid():N}@test.de";
        await admin.PostAsJsonAsync("/api/v1/users",
            new { email, displayName = "Tech", role = "technician", password = "geheim-123456" });

        var tech = Factory.CreateClient();
        var token = (await (await tech.PostAsJsonAsync("/api/v1/auth/login",
                new { email, password = "geheim-123456" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString()!;
        tech.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await tech.PostAsync("/api/v1/jobs/run-reminders", null)).StatusCode);
    }
}
