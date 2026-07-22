using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Domain.Messaging;
using Wm.Domain.Messaging.Application;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests;

/// <summary>Deterministische Test-Uhr für Adapter mit Zeitbezug.</summary>
internal sealed class TestClock(DateOnly today) : IClock
{
    public DateOnly Today { get; set; } = today;
}

/// <summary>B4 — Messaging-Adapter (Reminder-Planung, SendGate-Daten, Digest).</summary>
[Collection("pg")]
public sealed class MessagingAdapterTests(PostgresFixture fx)
{
    private static readonly DateOnly Today = new(2027, 3, 1);

    [Fact]
    public async Task GetSettings_liefert_die_Migration_010_Spalten()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await SetOrgEmail(fx, g.OrgId, "betrieb@shk-test.de");
        await using var ctx = fx.CreateContext(tenant);

        var settings = await new ReminderDataEfAdapter(ctx, tenant, new TestClock(Today))
            .GetSettingsAsync();

        Assert.Equal(g.OrgId, settings.OrganizationId);
        Assert.True(settings.ExternalRemindersEnabled);    // DB-Default
        Assert.True(settings.TestMode);                    // DB-Default (001)
        Assert.Equal(new[] { 7, 2, 1 }, settings.LeadDaysList);   // DB-Default (ADR-0048)
        Assert.Equal("betrieb@shk-test.de", settings.OrgEmail);
    }

    [Fact]
    public async Task Enqueue_dedupliziert_ueber_den_Unique_Index()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var taskId = await SeedDueTask(fx, tenant, g.PlanId, Today.AddDays(7));
        var adapter = new ReminderDataEfAdapter(ctx, tenant, new TestClock(Today));

        var n = new ReminderPlanner.PlannedNotification(
            "reminder_upcoming", taskId, g.CustomerId, "kunde@test.de");

        Assert.True(await adapter.EnqueueAsync(n));    // erster Versuch: eingefügt
        Assert.False(await adapter.EnqueueAsync(n));   // Wiederholung: Index blockt, KEIN Fehler

        var count = await fx.RawScalar(
            "SELECT count(*) FROM notification WHERE related_task_id = @t", ("t", taskId));
        Assert.Equal(1L, count);

        var existing = await adapter.GetExistingAsync();
        var e = Assert.Single(existing);
        Assert.Equal(("reminder_upcoming", taskId, g.CustomerId), (e.Template, e.TaskId, e.CustomerId));
    }

    [Fact]
    public async Task Candidates_filtern_Fenster_Status_und_SoftDelete()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        await TestData.InTx(ctx, async () =>
        {
            var c = await ctx.Customers.SingleAsync(c => c.Id == g.CustomerId);
            c.Email = "kunde@test.de";
            c.EmailConsent = true;
            await ctx.SaveChangesAsync();
        });

        var inWindow = await SeedDueTask(fx, tenant, g.PlanId, Today.AddDays(6));    // max Lead 7 (Default {7,2,1}) ⇒ drin
        await SeedDueTask(fx, tenant, g.PlanId, Today.AddDays(60));                   // außerhalb
        var scheduled = await SeedDueTask(fx, tenant, g.PlanId, Today.AddDays(3));    // wird terminiert
        var repo = new MaintenanceTaskEfRepository(ctx, tenant);
        await repo.UpdateStatusAsync(scheduled, TaskStatus.Scheduled);

        var adapter = new ReminderDataEfAdapter(ctx, tenant, new TestClock(Today));
        var candidates = await adapter.GetCandidatesAsync();

        var cand = Assert.Single(candidates);
        Assert.Equal((inWindow, g.CustomerId, "kunde@test.de", true),
            (cand.TaskId, cand.CustomerId, cand.CustomerEmail, cand.CustomerEmailConsent));

        // Soft-Delete (per WHERE, Vertragspunkt): gelöschter Kunde ⇒ keine Kandidaten
        await TestData.InTx(ctx, async () =>
        {
            var c = await ctx.Customers.SingleAsync(c => c.Id == g.CustomerId);
            c.DeletedAt = DateTimeOffset.UtcNow;
            await ctx.SaveChangesAsync();
        });
        Assert.Empty(await adapter.GetCandidatesAsync());
    }

    [Fact]
    public async Task KillSwitch_ist_default_aus_und_failclosed()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var adapter = new SendDataEfAdapter(ctx, tenant, new TestClock(Today));

        Assert.False(await adapter.IsGlobalSendPausedAsync());   // Seed aus Migration 010

        await ExecAsAdmin(fx, "UPDATE app_config SET value = 'true' WHERE key = 'external_send_paused'");
        try
        {
            Assert.True(await adapter.IsGlobalSendPausedAsync());

            // Fail-closed: fehlender Schlüssel ⇒ pausiert
            await ExecAsAdmin(fx, "DELETE FROM app_config WHERE key = 'external_send_paused'");
            Assert.True(await adapter.IsGlobalSendPausedAsync());
        }
        finally
        {
            await ExecAsAdmin(fx, """
                INSERT INTO app_config (key, value) VALUES ('external_send_paused', 'false')
                ON CONFLICT (key) DO UPDATE SET value = 'false'
                """);
        }
    }

    [Fact]
    public async Task Queue_MarkSent_MarkBlocked_und_Tageszaehler()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var clock = new TestClock(DateOnly.FromDateTime(DateTime.UtcNow));   // MarkSent schreibt now()
        var reminder = new ReminderDataEfAdapter(ctx, tenant, clock);
        var send = new SendDataEfAdapter(ctx, tenant, clock);

        var t1 = await SeedDueTask(fx, tenant, g.PlanId, Today.AddDays(3));
        var t2 = await SeedDueTask(fx, tenant, g.PlanId, Today.AddDays(4));
        await reminder.EnqueueAsync(new("reminder_upcoming", t1, g.CustomerId, "kunde@test.de"));
        await reminder.EnqueueAsync(new("reminder_upcoming", t2, g.CustomerId, "kunde@test.de"));

        var queued = await send.GetQueuedExternalAsync();
        Assert.Equal(2, queued.Count);
        Assert.Equal(0, await send.CountSentTodayAsync());

        // Testmodus-Realität: Versand ging an die BETRIEBSADRESSE — Journal zeigt das.
        await send.MarkSentAsync(queued[0].Id, "betrieb@shk-test.de");
        await send.MarkBlockedAsync(queued[1].Id, "Kunden-Consent liegt nicht (mehr) vor.");

        Assert.Equal(1, await send.CountSentTodayAsync());

        var sentEmail = await fx.RawScalar(
            "SELECT recipient_email FROM notification WHERE id = @id", ("id", queued[0].Id));
        Assert.Equal("betrieb@shk-test.de", sentEmail);
        var blockedDetail = await fx.RawScalar(
            "SELECT status_detail FROM notification WHERE id = @id", ("id", queued[1].Id));
        Assert.Equal("Kunden-Consent liegt nicht (mehr) vor.", blockedDetail);
        Assert.Empty(await send.GetQueuedExternalAsync());
    }

    [Fact]
    public async Task HasValidConsent_prueft_Consent_Email_und_SoftDelete()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var send = new SendDataEfAdapter(ctx, tenant, new TestClock(Today));

        Assert.False(await send.HasValidConsentAsync(g.CustomerId));   // kein Consent, keine Mail

        await TestData.InTx(ctx, async () =>
        {
            var c = await ctx.Customers.SingleAsync(c => c.Id == g.CustomerId);
            c.Email = "kunde@test.de"; c.EmailConsent = true;
            await ctx.SaveChangesAsync();
        });
        Assert.True(await send.HasValidConsentAsync(g.CustomerId));

        // Widerruf zwischen Planen und Senden (DIE Stolperfalle aus dem Plan):
        await TestData.InTx(ctx, async () =>
        {
            var c = await ctx.Customers.SingleAsync(c => c.Id == g.CustomerId);
            c.EmailConsent = false;
            await ctx.SaveChangesAsync();
        });
        Assert.False(await send.HasValidConsentAsync(g.CustomerId));
    }

    [Fact]
    public async Task WeeklyDigest_Empfaenger_und_Grobfilter()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);
        var digest = new WeeklyDigestDataEfAdapter(ctx, tenant);

        Assert.Null(await digest.GetRecipientAsync());     // Org ohne E-Mail ⇒ kein Digest

        await SetOrgEmail(fx, g.OrgId, "chef@shk-test.de");
        var recipient = await digest.GetRecipientAsync();
        Assert.NotNull(recipient);
        Assert.Equal(("Testbetrieb SHK", "chef@shk-test.de"), (recipient.OrgName, recipient.Email));

        var open = await SeedDueTask(fx, tenant, g.PlanId, Today.AddDays(20));
        var done = await SeedDueTask(fx, tenant, g.PlanId, Today.AddDays(50));
        var repo = new MaintenanceTaskEfRepository(ctx, tenant);
        await repo.UpdateStatusAsync(done, TaskStatus.Completed);   // terminal ⇒ vorgefiltert

        var tasks = await digest.GetTasksAsync();
        Assert.Contains(tasks, t => t.TaskId == open);
        Assert.DoesNotContain(tasks, t => t.TaskId == done);

        // Retention-Zählung (ADR-0041): zunächst niemand fällig; nach „Soft-Löschung vor
        // 11 Jahren" zählt der noch nicht anonymisierte Kunde (gleiche Regel wie der Bericht).
        Assert.Equal(0, await digest.GetRetentionDueCountAsync(10));
        await ExecAsAdmin(fx,
            $"UPDATE customer SET deleted_at = now() - interval '11 years' WHERE id = '{g.CustomerId}'");
        Assert.Equal(1, await digest.GetRetentionDueCountAsync(10));
        // Frist 20 Jahre ⇒ 11 Jahre alte Löschung noch nicht fällig.
        Assert.Equal(0, await digest.GetRetentionDueCountAsync(20));
    }

    // ---- Helfer ----

    private static async Task<Guid> SeedDueTask(
        PostgresFixture fx, TenantContext tenant, Guid planId, DateOnly dueFrom)
    {
        await using var ctx = fx.CreateContext(tenant);
        var repo = new MaintenanceTaskEfRepository(ctx, tenant);
        await repo.InsertTasksAsync(planId,
            [new DueWindow(dueFrom, dueFrom.AddDays(20))]);
        return await MaintenanceAdapterTests.GetSingleTaskId(fx, planId, dueFrom);
    }

    private static Task SetOrgEmail(PostgresFixture fx, Guid orgId, string email)
        => ExecAsAdmin(fx, $"UPDATE organization SET email = '{email}' WHERE id = '{orgId}'");

    private static async Task ExecAsAdmin(PostgresFixture fx, string sql)
    {
        await using var conn = new Npgsql.NpgsqlConnection(fx.AdminConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
