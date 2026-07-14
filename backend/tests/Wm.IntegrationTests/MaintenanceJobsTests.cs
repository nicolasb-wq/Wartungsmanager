using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Domain.Messaging;
using Wm.Domain.Messaging.Application;
using Wm.Infrastructure;
using Wm.Infrastructure.Jobs;
using Wm.Infrastructure.Mail;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests;

/// <summary>Zählt Mail-Versände statt zu senden (Job-Verifikation ohne SMTP).</summary>
file sealed class CountingMailTransport : IMailTransport
{
    public readonly List<OutgoingMail> Sent = [];
    public Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
    {
        lock (Sent) Sent.Add(mail);
        return Task.CompletedTask;
    }
}

/// <summary>
/// B7 — Job-Orchestrierung gegen echtes PostgreSQL. Prüft die org-übergreifende
/// Iteration (OrgEnumerator via Migrator-Policy) und den Reminder-Pfad
/// Plan→Send end-to-end (inkl. Testmodus-Umleitung an die Betriebsadresse).
/// </summary>
[Collection("pg")]
public sealed class MaintenanceJobsTests(PostgresFixture fx)
{
    private ServiceProvider BuildContainer()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddWmInfrastructure(fx.AppConnectionString);
        services.AddWmMail(new MailOptions());               // registriert Reminder-/Digest-Services
        services.AddSingleton<CountingMailTransport>();
        services.AddScoped<IMailTransport>(sp => sp.GetRequiredService<CountingMailTransport>());  // Fake gewinnt
        services.AddWmJobs(fx.MigratorConnectionString);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task OrgEnumerator_sieht_alle_Orgs_ueber_die_Migrator_Policy()
    {
        var a = await TestData.SeedOrgGraph(fx);
        var b = await TestData.SeedOrgGraph(fx);

        var enumerator = new OrgEnumerator(fx.MigratorConnectionString);
        var ids = await enumerator.AllOrganizationIdsAsync();

        Assert.Contains(a.OrgId, ids);
        Assert.Contains(b.OrgId, ids);
    }

    [Fact]
    public async Task RunReminders_plant_und_sendet_je_Org_im_Testmodus()
    {
        // Org mit Betriebsadresse (Testmodus-Umleitungsziel), Kunde mit Consent+Mail,
        // eine offene Aufgabe im Vorlauffenster (heute+7, Lead-Default 14).
        var orgId = Guid.NewGuid();
        var tenant = new TenantContext { OrganizationId = orgId };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var due = today.AddDays(7);

        await using (var ctx = fx.CreateContext(tenant))
        {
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
                ctx.Add(new Wm.Domain.Identity.Organization
                {
                    Id = orgId, Name = "Reminder-Betrieb", Email = "betrieb@shk-test.de",
                });
                ctx.AddRange(customer, property, asset, plan, task);
                await ctx.SaveChangesAsync();
            });
        }

        await using var provider = BuildContainer();
        var mail = provider.GetRequiredService<CountingMailTransport>();
        await provider.GetRequiredService<MaintenanceJobs>().RunRemindersAsync();

        // Genau eine externe Notification, versandt (Status sent), an die
        // BETRIEBSADRESSE umgeleitet (Testmodus AN per Default).
        var count = await fx.RawScalar(
            "SELECT count(*) FROM notification WHERE organization_id = @o AND is_external", ("o", orgId));
        Assert.Equal(1L, count);
        var status = await fx.RawScalar(
            "SELECT status FROM notification WHERE organization_id = @o", ("o", orgId));
        Assert.Equal("sent", status);
        var recipient = await fx.RawScalar(
            "SELECT recipient_email FROM notification WHERE organization_id = @o", ("o", orgId));
        Assert.Equal("betrieb@shk-test.de", recipient);

        var sent = Assert.Single(mail.Sent);
        Assert.Equal("betrieb@shk-test.de", sent.ToEmail);
        Assert.StartsWith("[TESTMODUS]", sent.Subject);
    }

    [Fact]
    public async Task RunReminders_ohne_Kandidaten_sendet_nichts()
    {
        await TestData.SeedOrgGraph(fx);   // Org ohne Reminder-Kandidaten

        await using var provider = BuildContainer();
        var mail = provider.GetRequiredService<CountingMailTransport>();
        await provider.GetRequiredService<MaintenanceJobs>().RunRemindersAsync();

        Assert.Empty(mail.Sent);
    }
}
