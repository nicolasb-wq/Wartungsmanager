using Microsoft.EntityFrameworkCore;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Domain.Messaging;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.IntegrationTests;

/// <summary>
/// B3-Pflichttest 1 — DER Beweis für ADR-0005: Jeder einzelne Enum-Wert wird
/// über EF geschrieben (der CHECK-Constraint der Migration validiert den
/// Textwert physisch), roh als Text zurückgelesen (Doppelbuchführung: die
/// Erwartungswerte stehen hier NOCHMAL, unabhängig von WmModelConfig) und
/// über EF in den C#-Enum zurückkonvertiert.
///
/// Die Theory-Daten entstehen aus Enum.GetValues: bekommt ein Enum einen neuen
/// Wert ohne Eintrag in der Erwartungstabelle, bricht der Test — gewollt.
/// </summary>
[Collection("pg")]
public sealed class EnumRoundtripTests(PostgresFixture fx)
{
    // ---- Erwartete DB-Textwerte laut Migrationen/ADR-0005 (bewusst dupliziert) ----
    private static readonly Dictionary<TaskStatus, string> TaskStatusDb = new()
    {
        [TaskStatus.Due] = "due", [TaskStatus.Scheduled] = "scheduled",
        [TaskStatus.Confirmed] = "confirmed", [TaskStatus.InProgress] = "in_progress",
        [TaskStatus.Completed] = "completed", [TaskStatus.Postponed] = "postponed",
        [TaskStatus.Failed] = "failed", [TaskStatus.Cancelled] = "cancelled",
    };
    private static readonly Dictionary<NotificationStatus, string> NotificationStatusDb = new()
    {
        [NotificationStatus.Queued] = "queued", [NotificationStatus.Sending] = "sending",
        [NotificationStatus.Sent] = "sent", [NotificationStatus.Delivered] = "delivered",
        [NotificationStatus.Bounced] = "bounced", [NotificationStatus.Failed] = "failed",
        [NotificationStatus.Blocked] = "blocked",
    };
    private static readonly Dictionary<ProtocolStatus, string> ProtocolStatusDb = new()
    {
        [ProtocolStatus.Draft] = "draft", [ProtocolStatus.Completed] = "completed",
    };
    private static readonly Dictionary<ProtocolItemResult, string> ProtocolItemResultDb = new()
    {
        [ProtocolItemResult.Ok] = "ok", [ProtocolItemResult.Defect] = "defect",
        [ProtocolItemResult.Na] = "na",
    };
    private static readonly Dictionary<ChecklistItemType, string> ChecklistItemTypeDb = new()
    {
        [ChecklistItemType.Check] = "check", [ChecklistItemType.Measurement] = "measurement",
        [ChecklistItemType.Note] = "note",
    };
    private static readonly Dictionary<DefectSeverity, string> DefectSeverityDb = new()
    {
        [DefectSeverity.Low] = "low", [DefectSeverity.Medium] = "medium",
        [DefectSeverity.High] = "high",
    };
    private static readonly Dictionary<DefectStatus, string> DefectStatusDb = new()
    {
        [DefectStatus.Open] = "open", [DefectStatus.Quoted] = "quoted",
        [DefectStatus.Done] = "done", [DefectStatus.Dismissed] = "dismissed",
    };
    private static readonly Dictionary<UserRole, string> UserRoleDb = new()
    {
        [UserRole.Admin] = "admin", [UserRole.Office] = "office",
        [UserRole.Technician] = "technician",
        [UserRole.Geschaeftsfuehrer] = "geschaeftsfuehrer",
        [UserRole.Disponent] = "disponent", [UserRole.Kunde] = "kunde",
    };

    private static TheoryData<TEnum, string> Cases<TEnum>(Dictionary<TEnum, string> expected)
        where TEnum : struct, Enum
    {
        var data = new TheoryData<TEnum, string>();
        foreach (var v in Enum.GetValues<TEnum>())
            data.Add(v, expected[v]);   // fehlender Eintrag ⇒ KeyNotFound ⇒ Test rot (gewollt)
        return data;
    }

    public static TheoryData<TaskStatus, string> TaskStatusCases => Cases(TaskStatusDb);
    public static TheoryData<NotificationStatus, string> NotificationStatusCases => Cases(NotificationStatusDb);
    public static TheoryData<ProtocolStatus, string> ProtocolStatusCases => Cases(ProtocolStatusDb);
    public static TheoryData<ProtocolItemResult, string> ProtocolItemResultCases => Cases(ProtocolItemResultDb);
    public static TheoryData<ChecklistItemType, string> ChecklistItemTypeCases => Cases(ChecklistItemTypeDb);
    public static TheoryData<DefectSeverity, string> DefectSeverityCases => Cases(DefectSeverityDb);
    public static TheoryData<DefectStatus, string> DefectStatusCases => Cases(DefectStatusDb);
    public static TheoryData<UserRole, string> UserRoleCases => Cases(UserRoleDb);

    // -------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(TaskStatusCases))]
    public async Task TaskStatus_Roundtrip(TaskStatus value, string dbText)
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };

        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(),
            PlanId = g.PlanId,
            Status = value,
            // ux_task_plan_duefrom_open: höchstens EINE nicht-stornierte Aufgabe
            // pro Plan+Monat — jeder Enum-Wert bekommt seinen eigenen Monat.
            DueFrom = new DateOnly(2027, 1 + (int)value, 1),
            DueUntil = new DateOnly(2027, 1 + (int)value, 28),
        };
        await using (var ctx = fx.CreateContext(tenant))
            await TestData.InTx(ctx, async () => { ctx.Add(task); await ctx.SaveChangesAsync(); });

        var raw = await fx.RawScalar("SELECT status FROM maintenance_task WHERE id = @id", ("id", task.Id));
        Assert.Equal(dbText, raw);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2, () => ctx2.MaintenanceTasks.SingleAsync(t => t.Id == task.Id));
        Assert.Equal(value, reloaded.Status);
    }

    [Theory]
    [MemberData(nameof(NotificationStatusCases))]
    public async Task NotificationStatus_Roundtrip(NotificationStatus value, string dbText)
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };

        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            Template = "reminder_upcoming",
            RecipientEmail = "kunde@example.de",
            Status = value,
        };
        await using (var ctx = fx.CreateContext(tenant))
            await TestData.InTx(ctx, async () => { ctx.Add(notification); await ctx.SaveChangesAsync(); });

        var raw = await fx.RawScalar("SELECT status FROM notification WHERE id = @id", ("id", notification.Id));
        Assert.Equal(dbText, raw);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2, () => ctx2.Notifications.SingleAsync(n => n.Id == notification.Id));
        Assert.Equal(value, reloaded.Status);
    }

    [Theory]
    [MemberData(nameof(ProtocolStatusCases))]
    public async Task ProtocolStatus_Roundtrip(ProtocolStatus value, string dbText)
    {
        var (tenant, protocolId) = await SeedProtocol(fx, value);

        var raw = await fx.RawScalar("SELECT status FROM protocol WHERE id = @id", ("id", protocolId));
        Assert.Equal(dbText, raw);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2, () => ctx2.Protocols.SingleAsync(p => p.Id == protocolId));
        Assert.Equal(value, reloaded.Status);
    }

    [Theory]
    [MemberData(nameof(ProtocolItemResultCases))]
    public async Task ProtocolItemResult_Roundtrip(ProtocolItemResult value, string dbText)
    {
        var (tenant, itemId) = await SeedProtocolItem(fx, value);

        var raw = await fx.RawScalar("SELECT result FROM protocol_item WHERE id = @id", ("id", itemId));
        Assert.Equal(dbText, raw);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2, () => ctx2.ProtocolItems.SingleAsync(i => i.Id == itemId));
        Assert.Equal(value, reloaded.Result);
    }

    /// <summary>Der Sonderfall, der den nullable Converter beweist: NULL bleibt NULL.</summary>
    [Fact]
    public async Task ProtocolItemResult_Null_Roundtrip()
    {
        var (tenant, itemId) = await SeedProtocolItem(fx, result: null);

        var raw = await fx.RawScalar("SELECT result FROM protocol_item WHERE id = @id", ("id", itemId));
        Assert.Equal(DBNull.Value, raw);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2, () => ctx2.ProtocolItems.SingleAsync(i => i.Id == itemId));
        Assert.Null(reloaded.Result);
    }

    [Theory]
    [MemberData(nameof(ChecklistItemTypeCases))]
    public async Task ChecklistItemType_Roundtrip_Template_und_ProtocolItem(ChecklistItemType value, string dbText)
    {
        // Beide Properties nutzen dieselbe Map, sind aber SEPARAT registriert —
        // hier werden beide Registrierungen einzeln bewiesen.
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };

        var template = new ChecklistTemplate
        {
            Id = Guid.NewGuid(),
            OrganizationId = g.OrgId,   // kein ITenantEntity (nullable Org) → explizit
            Name = "Wartung Gastherme",
        };
        var templateItem = new ChecklistItemTemplate
        {
            Id = Guid.NewGuid(),
            OrganizationId = g.OrgId,
            TemplateId = template.Id,
            Position = 1,
            Label = "Brennerdruck prüfen",
            ItemType = value,
        };
        await using (var ctx = fx.CreateContext(tenant))
            await TestData.InTx(ctx, async () => { ctx.AddRange(template, templateItem); await ctx.SaveChangesAsync(); });

        var rawTemplate = await fx.RawScalar(
            "SELECT item_type FROM checklist_item_template WHERE id = @id", ("id", templateItem.Id));
        Assert.Equal(dbText, rawTemplate);

        var (_, itemId) = await SeedProtocolItem(fx, ProtocolItemResult.Ok, itemType: value);
        var rawItem = await fx.RawScalar("SELECT item_type FROM protocol_item WHERE id = @id", ("id", itemId));
        Assert.Equal(dbText, rawItem);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2,
            () => ctx2.ChecklistItemTemplates.SingleAsync(i => i.Id == templateItem.Id));
        Assert.Equal(value, reloaded.ItemType);
    }

    [Theory]
    [MemberData(nameof(DefectSeverityCases))]
    public async Task DefectSeverity_Roundtrip(DefectSeverity value, string dbText)
    {
        var (tenant, defectId) = await SeedDefect(fx, severity: value, status: DefectStatus.Open);

        var raw = await fx.RawScalar("SELECT severity FROM defect WHERE id = @id", ("id", defectId));
        Assert.Equal(dbText, raw);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2, () => ctx2.Defects.SingleAsync(d => d.Id == defectId));
        Assert.Equal(value, reloaded.Severity);
    }

    [Theory]
    [MemberData(nameof(DefectStatusCases))]
    public async Task DefectStatus_Roundtrip(DefectStatus value, string dbText)
    {
        var (tenant, defectId) = await SeedDefect(fx, severity: DefectSeverity.Medium, status: value);

        var raw = await fx.RawScalar("SELECT status FROM defect WHERE id = @id", ("id", defectId));
        Assert.Equal(dbText, raw);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2, () => ctx2.Defects.SingleAsync(d => d.Id == defectId));
        Assert.Equal(value, reloaded.Status);
    }

    [Theory]
    [MemberData(nameof(UserRoleCases))]
    public async Task UserRole_Roundtrip(UserRole value, string dbText)
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = $"{dbText}@testbetrieb.de",   // UNIQUE (org, email)
            DisplayName = "Test-User",
            Role = value,
            // Etappe B: DB-CHECK verlangt für Rolle Kunde einen customer_id (sonst NULL).
            CustomerId = value == UserRole.Kunde ? g.CustomerId : null,
        };
        await using (var ctx = fx.CreateContext(tenant))
            await TestData.InTx(ctx, async () => { ctx.Add(user); await ctx.SaveChangesAsync(); });

        var raw = await fx.RawScalar("SELECT role FROM app_user WHERE id = @id", ("id", user.Id));
        Assert.Equal(dbText, raw);

        await using var ctx2 = fx.CreateContext(tenant);
        var reloaded = await TestData.InTx(ctx2, () => ctx2.Users.SingleAsync(u => u.Id == user.Id));
        Assert.Equal(value, reloaded.Role);
    }

    // ---- Seed-Helfer für FK-Ketten bis Protokoll/Defekt ----

    private static async Task<(TenantContext Tenant, Guid ProtocolId)> SeedProtocol(
        PostgresFixture fx, ProtocolStatus status)
    {
        var g = await TestData.SeedOrgGraph(fx);
        var tenant = new TenantContext { OrganizationId = g.OrgId };

        var task = new MaintenanceTask
        {
            Id = Guid.NewGuid(),
            PlanId = g.PlanId,
            Status = TaskStatus.InProgress,
            DueFrom = new DateOnly(2027, 1, 1),
            DueUntil = new DateOnly(2027, 1, 31),
        };
        var protocol = new Wm.Domain.Maintenance.Protocol
        {
            Id = Guid.NewGuid(),
            TaskId = task.Id,
            Status = status,
            StartedAt = DateTimeOffset.UtcNow,
            // Freeze-Trigger feuert nur bei UPDATE/DELETE — direkter INSERT
            // als 'completed' ist der einzige Weg, diesen Wert zu testen.
            CompletedAt = status == ProtocolStatus.Completed ? DateTimeOffset.UtcNow : null,
        };
        await using var ctx = fx.CreateContext(tenant);
        await TestData.InTx(ctx, async () => { ctx.AddRange(task, protocol); await ctx.SaveChangesAsync(); });
        return (tenant, protocol.Id);
    }

    private static async Task<(TenantContext Tenant, Guid ItemId)> SeedProtocolItem(
        PostgresFixture fx, ProtocolItemResult? result,
        ChecklistItemType itemType = ChecklistItemType.Check)
    {
        // Items MÜSSEN an ein Draft-Protokoll: trg_protocol_item_freeze blockiert
        // INSERT in abgeschlossene Protokolle physisch.
        var (tenant, protocolId) = await SeedProtocol(fx, ProtocolStatus.Draft);

        var item = new ProtocolItem
        {
            Id = Guid.NewGuid(),
            ProtocolId = protocolId,
            Position = 1,
            Label = "Abgasweg prüfen",
            ItemType = itemType,
            Result = result,
            MeasuredValue = itemType == ChecklistItemType.Measurement ? 20.5m : null,
            Unit = itemType == ChecklistItemType.Measurement ? "mbar" : null,
        };
        await using var ctx = fx.CreateContext(tenant);
        await TestData.InTx(ctx, async () => { ctx.Add(item); await ctx.SaveChangesAsync(); });
        return (tenant, item.Id);
    }

    private static async Task<(TenantContext Tenant, Guid DefectId)> SeedDefect(
        PostgresFixture fx, DefectSeverity severity, DefectStatus status)
    {
        var (tenant, protocolId) = await SeedProtocol(fx, ProtocolStatus.Draft);

        var defect = new Defect
        {
            Id = Guid.NewGuid(),
            ProtocolId = protocolId,
            Description = "Dichtung am Brenner porös",
            Severity = severity,
            Status = status,
        };
        await using var ctx = fx.CreateContext(tenant);
        await TestData.InTx(ctx, async () => { ctx.Add(defect); await ctx.SaveChangesAsync(); });
        return (tenant, defect.Id);
    }
}
