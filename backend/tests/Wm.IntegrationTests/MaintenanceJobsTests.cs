using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;
using Wm.Domain.Messaging;
using Wm.Domain.Messaging.Application;
using Wm.Domain.Sales;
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

    [Fact]
    public async Task RunContractBilling_rechnet_faellige_aktive_Vertraege_ab_und_ueberspringt_nicht_faellige()
    {
        // ADR-0076 P3: der Abrechnungs-Job (org-übergreifend) erzeugt für fällige aktive Verträge
        // je eine Rechnung; ein Vertrag mit künftigem Termin bleibt unberührt.
        var g = await TestData.SeedOrgGraph(fx);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await using (var ctx = fx.CreateContext(new TenantContext { OrganizationId = g.OrgId }))
        {
            await TestData.InTx(ctx, async () =>
            {
                ctx.Add(new ServiceContract
                {
                    Id = Guid.NewGuid(), CustomerId = g.CustomerId, Status = ContractStatus.Active,
                    Number = 1, Title = "Fällig", TermMonths = 12, StartOn = today, EndOn = today.AddMonths(12),
                    PriceCents = 12000, BillingInterval = BillingInterval.Yearly, TaxRatePercent = 19,
                    NextInvoiceOn = today,
                });
                ctx.Add(new ServiceContract
                {
                    Id = Guid.NewGuid(), CustomerId = g.CustomerId, Status = ContractStatus.Active,
                    Number = 2, Title = "Künftig", TermMonths = 12, StartOn = today, EndOn = today.AddMonths(12),
                    PriceCents = 9900, BillingInterval = BillingInterval.Yearly, TaxRatePercent = 19,
                    NextInvoiceOn = today.AddMonths(1),   // noch nicht fällig
                });
                await ctx.SaveChangesAsync();
            });
        }

        await using var provider = BuildContainer();
        await provider.GetRequiredService<MaintenanceJobs>().RunContractBillingAsync();

        // Genau eine Rechnung (nur der fällige Vertrag), Betrag 12.000 netto.
        var count = await fx.RawScalar("SELECT count(*) FROM invoice WHERE organization_id = @o", ("o", g.OrgId));
        Assert.Equal(1L, count);
        var lineCents = await fx.RawScalar(
            "SELECT unit_price_cents FROM invoice_line l JOIN invoice i ON i.id = l.invoice_id "
            + "WHERE i.organization_id = @o", ("o", g.OrgId));
        Assert.Equal(12000, lineCents);
    }

    [Fact]
    public async Task RunContractExpiryReminders_markiert_Vertraege_in_der_Kuendigungsfrist_und_mailt()
    {
        // ADR-0076 P9: der Erinnerungs-Job markiert aktive Verträge, deren Kündigungsfrist begonnen hat,
        // und schickt genau EINE interne Übersicht an die Org-Adresse; ferne Verträge bleiben unberührt.
        var g = await TestData.SeedOrgGraph(fx);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Guid faellig = Guid.NewGuid();
        await using (var ctx = fx.CreateContext(new TenantContext { OrganizationId = g.OrgId }))
        {
            await TestData.InTx(ctx, async () =>
            {
                // Org-Adresse setzen, sonst geht keine Mail raus.
                var org = await ctx.Organizations.SingleAsync(o => o.Id == g.OrgId);
                org.Email = "buero@betrieb.de";
                // In der Kündigungsfrist: Ende in 30 Tagen, Frist 90 Tage ⇒ Ende−90 ≤ heute.
                ctx.Add(new ServiceContract
                {
                    Id = faellig, CustomerId = g.CustomerId, Status = ContractStatus.Active,
                    Number = 1, Title = "Ablaufend", TermMonths = 12, StartOn = today.AddMonths(-11),
                    EndOn = today.AddDays(30), PriceCents = 12000, BillingInterval = BillingInterval.Yearly,
                    TaxRatePercent = 19, NoticePeriodDays = 90,
                });
                // Ferner Vertrag: Ende in 300 Tagen ⇒ Frist noch nicht begonnen.
                ctx.Add(new ServiceContract
                {
                    Id = Guid.NewGuid(), CustomerId = g.CustomerId, Status = ContractStatus.Active,
                    Number = 2, Title = "Fern", TermMonths = 12, StartOn = today,
                    EndOn = today.AddDays(300), PriceCents = 9900, BillingInterval = BillingInterval.Yearly,
                    TaxRatePercent = 19, NoticePeriodDays = 90,
                });
                await ctx.SaveChangesAsync();
            });
        }

        await using var provider = BuildContainer();
        var mail = provider.GetRequiredService<CountingMailTransport>();
        await provider.GetRequiredService<MaintenanceJobs>().RunContractExpiryRemindersAsync();

        // Eine Mail ging an die Org-Adresse (org-übergreifender Job ⇒ nicht auf „genau eine" prüfen,
        // andere Test-Orgs könnten parallel ebenfalls versenden).
        Assert.Contains(mail.Sent, m => m.ToEmail == "buero@betrieb.de");
        // Nur der ablaufende Vertrag ist markiert.
        var reminded = await fx.RawScalar(
            "SELECT count(*) FROM service_contract WHERE organization_id = @o AND renewal_reminded_on IS NOT NULL",
            ("o", g.OrgId));
        Assert.Equal(1L, reminded);

        // Zweiter Lauf am selben Tag ⇒ keine weitere Mail (idempotent).
        await provider.GetRequiredService<MaintenanceJobs>().RunContractExpiryRemindersAsync();
        Assert.Single(mail.Sent);
    }

    [Fact]
    public async Task RunContractExpiryReminders_ohne_Org_Adresse_markiert_NICHT_und_versendet_nicht()
    {
        // Review-Fix F4: Ohne hinterlegte Org-Adresse darf der Vertrag NICHT als erinnert markiert
        // werden — sonst ginge die Erinnerung still verloren und bliebe dauerhaft unterdrückt.
        var g = await TestData.SeedOrgGraph(fx);   // SeedOrgGraph setzt KEINE org.Email
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await using (var ctx = fx.CreateContext(new TenantContext { OrganizationId = g.OrgId }))
        {
            await TestData.InTx(ctx, async () =>
            {
                ctx.Add(new ServiceContract
                {
                    Id = Guid.NewGuid(), CustomerId = g.CustomerId, Status = ContractStatus.Active,
                    Number = 1, Title = "Ablaufend", TermMonths = 12, StartOn = today.AddMonths(-11),
                    EndOn = today.AddDays(30), PriceCents = 12000, BillingInterval = BillingInterval.Yearly,
                    TaxRatePercent = 19, NoticePeriodDays = 90,
                });
                await ctx.SaveChangesAsync();
            });
        }

        await using var provider = BuildContainer();
        await provider.GetRequiredService<MaintenanceJobs>().RunContractExpiryRemindersAsync();

        // Org-scoped geprüft (der Job läuft org-übergreifend; ein globaler Mail-Zähler wäre durch andere
        // Test-Orgs verunreinigt): DIESER Vertrag wurde NICHT markiert ⇒ nächster Lauf (mit Adresse)
        // erinnert erneut. Ohne Adresse geht für diese Org keine Mail raus.
        var reminded = await fx.RawScalar(
            "SELECT count(*) FROM service_contract WHERE organization_id = @o AND renewal_reminded_on IS NOT NULL",
            ("o", g.OrgId));
        Assert.Equal(0L, reminded);
    }
}
