using Microsoft.EntityFrameworkCore;
using Wm.Domain.Documents.Application;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Adapters;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests;

/// <summary>B4 — Protokoll- und Defect-Adapter (heikelster Schreibpfad).</summary>
[Collection("pg")]
public sealed class ProtocolDefectAdapterTests(PostgresFixture fx)
{
    [Fact]
    public async Task GetState_liefert_PlanId_ueber_den_Task_Join()
    {
        var s = await SeedDraftProtocol(fx);
        await using var ctx = fx.CreateContext(s.Tenant);
        var port = new ProtocolEfAdapter(ctx);

        var state = await port.GetStateAsync(s.ProtocolId);
        Assert.NotNull(state);
        Assert.Equal((s.TaskId, s.PlanId, ProtocolStatus.Draft, (string?)null),
            (state.TaskId, state.PlanId, state.Status, state.ContentHash));

        Assert.Null(await port.GetStateAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task GetItems_kommt_kanonisch_und_in_Positionsreihenfolge()
    {
        var s = await SeedDraftProtocol(fx);
        await using var ctx = fx.CreateContext(s.Tenant);
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(
                new ProtocolItem { Id = Guid.NewGuid(), ProtocolId = s.ProtocolId, Position = 2,
                    Label = "Dichtheit prüfen", Result = ProtocolItemResult.Defect },
                new ProtocolItem { Id = Guid.NewGuid(), ProtocolId = s.ProtocolId, Position = 1,
                    Label = "Brennerdruck", ItemType = ChecklistItemType.Measurement,
                    Result = ProtocolItemResult.Ok, MeasuredValue = 20.5m, Unit = "mbar" });
            await ctx.SaveChangesAsync();
        });

        var items = await new ProtocolEfAdapter(ctx).GetItemsAsync(s.ProtocolId);

        Assert.Equal(2, items.Count);
        Assert.Equal((1, "Brennerdruck", 20.5m, "mbar"),
            (items[0].Position, items[0].Label, items[0].MeasuredValue, items[0].Unit));
        Assert.Equal(ProtocolHash.ItemResult.Defect, items[1].Result);   // ToContent-Kanonisierung
    }

    [Fact]
    public async Task Complete_friert_Protokoll_Task_und_Plan_atomar_ein()
    {
        var s = await SeedDraftProtocol(fx, withItem: true);
        await using var ctx = fx.CreateContext(s.Tenant);
        var port = new ProtocolEfAdapter(ctx);
        var completedOn = new DateOnly(2027, 4, 12);

        await port.CompleteAsync(s.ProtocolId, "hash-abc", "Frau Meier",
            "data:image/png;base64,iVBORw0KGgo=", false, s.TaskId, s.PlanId, completedOn);

        Assert.Equal("completed", await fx.RawScalar(
            "SELECT status FROM protocol WHERE id = @id", ("id", s.ProtocolId)));
        Assert.Equal("hash-abc", await fx.RawScalar(
            "SELECT content_hash FROM protocol WHERE id = @id", ("id", s.ProtocolId)));
        // C5 (Migration 015): die Unterschrift wird im selben Freeze-UPDATE persistiert.
        Assert.Equal("data:image/png;base64,iVBORw0KGgo=", await fx.RawScalar(
            "SELECT signature_data_url FROM protocol WHERE id = @id", ("id", s.ProtocolId)));
        Assert.Equal("completed", await fx.RawScalar(
            "SELECT status FROM maintenance_task WHERE id = @id", ("id", s.TaskId)));
        Assert.Equal(completedOn, await fx.RawScalar(
            "SELECT last_completed_on FROM maintenance_plan WHERE id = @id", ("id", s.PlanId)));

        // Zweiter DIREKTER Port-Aufruf (Race-Verlierer): 0 Zeilen im Draft-Filter ⇒
        // ProtocolNotDraftException, OHNE in den Freeze-Trigger zu laufen — der
        // Handler übersetzt das in 409 (nicht 500).
        var ex = await Assert.ThrowsAsync<Wm.Domain.Documents.Application.ProtocolNotDraftException>(
            () => port.CompleteAsync(s.ProtocolId, "hash-anders", null, null, true,
                s.TaskId, s.PlanId, completedOn));
        Assert.Contains("nicht (mehr) im Entwurfsstatus", ex.Message);
        Assert.Equal("hash-abc", await fx.RawScalar(
            "SELECT content_hash FROM protocol WHERE id = @id", ("id", s.ProtocolId)));
    }

    [Fact]
    public async Task Complete_via_Service_ist_idempotent_LESEND()
    {
        var s = await SeedDraftProtocol(fx, withItem: true);
        await using var ctx = fx.CreateContext(s.Tenant);
        var service = new ProtocolCompletionService(new ProtocolEfAdapter(ctx));

        var first = await service.CompleteAsync(s.ProtocolId, "Herr Kunz", null, false, new DateOnly(2027, 5, 3));
        Assert.False(first.WasAlreadyComplete);

        // Client-Retry (Idempotency): liefert den GESPEICHERTEN Hash, schreibt nichts.
        var second = await service.CompleteAsync(s.ProtocolId, "Herr Kunz", null, false, new DateOnly(2027, 5, 3));
        Assert.True(second.WasAlreadyComplete);
        Assert.Equal(first.ContentHash, second.ContentHash);
    }

    [Fact]
    public async Task Complete_rollt_alles_zurueck_wenn_ein_Teil_fehlschlaegt()
    {
        var s = await SeedDraftProtocol(fx, withItem: true);
        await using var ctx = fx.CreateContext(s.Tenant);
        var port = new ProtocolEfAdapter(ctx);

        // Falsche PlanId ⇒ dritter Schritt findet 0 Zeilen ⇒ GESAMTE Transaktion zurück.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => port.CompleteAsync(s.ProtocolId, "hash-x", "X", null, false,
                s.TaskId, Guid.NewGuid(), new DateOnly(2027, 6, 1)));

        Assert.Equal("draft", await fx.RawScalar(
            "SELECT status FROM protocol WHERE id = @id", ("id", s.ProtocolId)));
        Assert.NotEqual("completed", await fx.RawScalar(
            "SELECT status FROM maintenance_task WHERE id = @id", ("id", s.TaskId)));
    }

    [Fact]
    public async Task Defect_Pipeline_liefert_nur_open_und_quoted()
    {
        var s = await SeedDraftProtocol(fx);
        await using var ctx = fx.CreateContext(s.Tenant);
        var port = new DefectEfAdapter(ctx);

        Guid Add(DefectStatus status)
        {
            var id = Guid.NewGuid();
            ctx.Add(new Defect { Id = id, ProtocolId = s.ProtocolId,
                Description = $"Mangel {status}", Status = status });
            return id;
        }
        Guid open = default, quoted = default;
        await TestData.InTx(ctx, async () =>
        {
            open = Add(DefectStatus.Open);
            quoted = Add(DefectStatus.Quoted);
            Add(DefectStatus.Done);
            Add(DefectStatus.Dismissed);
            await ctx.SaveChangesAsync();
        });

        var opportunities = await port.GetOpenOpportunitiesAsync();
        Assert.Equal(2, opportunities.Count);
        Assert.Contains(opportunities, o => o.DefectId == open);
        Assert.Contains(opportunities, o => o.DefectId == quoted);
    }

    [Fact]
    public async Task Defect_Status_Roundtrip_und_NotFound()
    {
        var s = await SeedDraftProtocol(fx);
        await using var ctx = fx.CreateContext(s.Tenant);
        var port = new DefectEfAdapter(ctx);
        var id = Guid.NewGuid();
        await TestData.InTx(ctx, async () =>
        {
            ctx.Add(new Defect { Id = id, ProtocolId = s.ProtocolId,
                Description = "Pumpe defekt", Status = DefectStatus.Open });
            await ctx.SaveChangesAsync();
        });

        Assert.Equal(DefectStatus.Open, await port.GetStatusAsync(id));
        await port.UpdateStatusAsync(id, DefectStatus.Quoted);
        Assert.Equal(DefectStatus.Quoted, await port.GetStatusAsync(id));

        Assert.Null(await port.GetStatusAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<DefectNotFoundException>(
            () => port.UpdateStatusAsync(Guid.NewGuid(), DefectStatus.Done));
    }

    // ---- Helfer ----

    private sealed record ProtocolSeed(TenantContext Tenant, Guid ProtocolId, Guid TaskId, Guid PlanId);

    private static async Task<ProtocolSeed> SeedDraftProtocol(PostgresFixture fx, bool withItem = false)
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };
        await using var ctx = fx.CreateContext(tenant);

        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(), PlanId = g.PlanId, Status = TaskStatus.InProgress,
            DueFrom = new DateOnly(2027, 4, 1), DueUntil = new DateOnly(2027, 4, 30),
        };
        var protocol = new Protocol
        {
            Id = Guid.NewGuid(), TaskId = task.Id, StartedAt = DateTimeOffset.UtcNow,
        };
        await TestData.InTx(ctx, async () =>
        {
            ctx.AddRange(task, protocol);
            if (withItem)
                ctx.Add(new ProtocolItem { Id = Guid.NewGuid(), ProtocolId = protocol.Id,
                    Position = 1, Label = "Sichtprüfung", Result = ProtocolItemResult.Ok });
            await ctx.SaveChangesAsync();
        });
        return new ProtocolSeed(tenant, protocol.Id, task.Id, g.PlanId);
    }
}
