using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests;

/// <summary>
/// Code-Review-Härtung (Race Condition): das DB-Konfliktnetz gegen
/// Techniker-Doppelbuchung (Migration 017) durch den echten EF-Adapter. Eine
/// überlappende Buchung wird abgelehnt UND als TaskId gemeldet, ohne die erste
/// zu kippen (Teilfehler-Prinzip).
/// </summary>
[Collection("pg")]
public sealed class BulkSchedulingAdapterTests(PostgresFixture fx)
{
    private static readonly DateTimeOffset Start = new(2027, 1, 10, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Ueberlappende_Buchung_wird_abgelehnt_und_gemeldet_ohne_die_erste_zu_kippen()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);

        var techId = Guid.NewGuid();
        var task1 = NewTask(g.PlanId, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));
        var task2 = NewTask(g.PlanId, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28));
        await TestData.InTx(ctx, async () =>
        {
            ctx.Add(new AppUser { Id = techId, Email = $"tech-{techId:N}@test.de",
                DisplayName = "Techniker", Role = UserRole.Technician });
            ctx.AddRange(task1, task2);
            await ctx.SaveChangesAsync();
        });

        var port = new BulkSchedulingEfAdapter(ctx);

        // Erste Buchung 10:00–11:00 geht durch.
        var r1 = await port.PersistScheduledAsync(
            [new BulkScheduler.Request(task1.Id, techId, Start, Start.AddHours(1))]);
        Assert.Empty(r1);

        // Überlappend 10:30–11:30 beim SELBEN Techniker ⇒ von der DB abgelehnt + gemeldet.
        var r2 = await port.PersistScheduledAsync(
            [new BulkScheduler.Request(task2.Id, techId, Start.AddMinutes(30), Start.AddMinutes(90))]);
        Assert.Single(r2);
        Assert.Equal(task2.Id, r2[0]);

        // task2 wurde NICHT gebucht (bleibt 'due'); task1 bleibt terminiert.
        Assert.Equal("due", await fx.RawScalar(
            "SELECT status FROM maintenance_task WHERE id = @id", ("id", task2.Id)));
        Assert.Equal("scheduled", await fx.RawScalar(
            "SELECT status FROM maintenance_task WHERE id = @id", ("id", task1.Id)));
    }

    [Fact]
    public async Task Anschlusstermin_und_anderer_Techniker_sind_kein_Konflikt()
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);

        var (t1, t2) = (Guid.NewGuid(), Guid.NewGuid());
        var task1 = NewTask(g.PlanId, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));
        var task2 = NewTask(g.PlanId, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28));
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(
                new AppUser { Id = t1, Email = $"a-{t1:N}@test.de", DisplayName = "A", Role = UserRole.Technician },
                new AppUser { Id = t2, Email = $"b-{t2:N}@test.de", DisplayName = "B", Role = UserRole.Technician });
            ctx.AddRange(task1, task2);
            await ctx.SaveChangesAsync();
        });
        var port = new BulkSchedulingEfAdapter(ctx);

        await port.PersistScheduledAsync([new BulkScheduler.Request(task1.Id, t1, Start, Start.AddHours(1))]);
        // Anschluss 11:00–12:00 beim selben Techniker (halboffen ⇒ kein Overlap) …
        var anschluss = await port.PersistScheduledAsync(
            [new BulkScheduler.Request(task2.Id, t1, Start.AddHours(1), Start.AddHours(2))]);
        Assert.Empty(anschluss);

        // … und derselbe Slot 10:00–11:00 bei einem ANDEREN Techniker ist frei.
        var task3 = NewTask(g.PlanId, new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 31));
        await TestData.InTx(ctx, async () => { ctx.Add(task3); await ctx.SaveChangesAsync(); });
        var anderer = await port.PersistScheduledAsync(
            [new BulkScheduler.Request(task3.Id, t2, Start, Start.AddHours(1))]);
        Assert.Empty(anderer);
    }

    private static MaintenanceTask NewTask(Guid planId, DateOnly from, DateOnly until)
        => new() { Id = Guid.NewGuid(), PlanId = planId, Status = TaskStatus.Due, DueFrom = from, DueUntil = until };
}
