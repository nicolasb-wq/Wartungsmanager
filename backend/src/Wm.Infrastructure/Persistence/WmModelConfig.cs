using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Domain.Sales;
using Wm.Domain.Messaging;
// ImplicitUsings bringen System.Threading.Tasks mit — dessen TaskStatus kollidiert
// mit unserem Domänen-Enum. Alias macht die Domäne eindeutig.
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Persistence;

/// <summary>
/// B2 — Zentrale Modell-Konfiguration: bringt die C#-Entities mit dem
/// SQL-First-Schema (db/migrations) in Deckung. Drei Aufgaben:
///  1. snake_case für ALLE Tabellen- und Spaltennamen (die Migrationen sind die
///     Wahrheit; EF-Default wäre PascalCase → würde nicht finden).
///  2. Tabellennamen im SINGULAR (organization, app_user, …) — die Migrationen
///     nutzen Singular, EF würde standardmäßig pluralisieren.
///  3. ADR-0005-PFLICHT: JEDES Enum als .HasConversion&lt;string&gt;() mit den
///     exakten DB-CHECK-Textwerten. EF-Default (int) würde die text+CHECK-Spalten
///     brechen. Sonderfälle (InProgress→in_progress, Na→na) über explizite Maps.
///
/// Bewusst KEINE EFCore.NamingConventions-Abhängigkeit (ADR-0003): die
/// snake_case-Ableitung ist wenige Zeilen und wir haben Singular-Sonderfälle,
/// die eine Pauschal-Konvention ohnehin überschreiben müsste.
///
/// ⚠️ CI-VERIFIKATION AUSSTEHEND: Dieses Mapping kompiliert erst mit NuGet-EF.
/// Der Roundtrip-Test jedes Enum-Werts gegen echtes PostgreSQL kommt in B3
/// (Testcontainers) — DORT wird bewiesen, dass die Textwerte den CHECKs genügen.
/// </summary>
internal static class WmModelConfig
{
    /// <summary>Manuelle Tabellennamen (Singular) — decken die Migrationen 1:1 ab.</summary>
    private static readonly Dictionary<Type, string> TableNames = new()
    {
        [typeof(Organization)] = "organization",
        [typeof(AppUser)] = "app_user",
        [typeof(RefreshToken)] = "refresh_token",
        [typeof(PersonMapping)] = "person_mapping",   // CC-1 (Migration 067)
        [typeof(Customer)] = "customer",
        [typeof(Property)] = "property",
        [typeof(Room)] = "room",
        [typeof(AssetCategory)] = "asset_category",
        [typeof(Asset)] = "asset",
        [typeof(MaintenancePlan)] = "maintenance_plan",
        [typeof(MaintenanceTask)] = "maintenance_task",
        [typeof(Notification)] = "notification",
        [typeof(ChecklistTemplate)] = "checklist_template",
        [typeof(ChecklistItemTemplate)] = "checklist_item_template",
        [typeof(Protocol)] = "protocol",
        [typeof(ProtocolItem)] = "protocol_item",
        [typeof(ProtocolPdf)] = "protocol_pdf",
        [typeof(ProtocolPhoto)] = "protocol_photo",
        [typeof(Defect)] = "defect",
    };

    public static void Apply(ModelBuilder b)
    {
        // (1)+(2) Tabellen- und Spaltennamen
        foreach (var entity in b.Model.GetEntityTypes())
        {
            var clr = entity.ClrType;
            entity.SetTableName(TableNames.TryGetValue(clr, out var t) ? t : ToSnake(clr.Name));

            foreach (var prop in entity.GetProperties())
                prop.SetColumnName(ToSnake(prop.Name));
        }

        // (3) ADR-0005: Enum-String-Konverter je Property. Reihenfolge egal, da
        // jede Konfiguration die betroffene Property gezielt adressiert.
        MapEnum(b, (MaintenanceTask e) => e.Status, TaskStatusMap);
        MapEnum(b, (Notification e) => e.Status, NotificationStatusMap);
        MapEnum(b, (Protocol e) => e.Status, ProtocolStatusMap);
        // 025: DefectPhotoIds ist eine abgeleitete Sicht (LoadAsync füllt sie), KEINE Spalte.
        b.Entity<ProtocolItem>().Ignore(e => e.DefectPhotoIds);
        MapEnum(b, (ProtocolItem e) => e.ItemType, ChecklistItemTypeMap);
        MapEnumNullable(b, (ProtocolItem e) => e.Result, ProtocolItemResultMap);
        MapEnumNullable(b, (ProtocolItem e) => e.DefectSeverity, DefectSeverityMap);   // Migration 012
        MapEnum(b, (ChecklistItemTemplate e) => e.ItemType, ChecklistItemTypeMap);
        MapEnum(b, (Defect e) => e.Severity, DefectSeverityMap);
        MapEnum(b, (Defect e) => e.Status, DefectStatusMap);
        MapEnum(b, (AppUser e) => e.Role, UserRoleMap);
        // CC-1 (Migration 067): Die DB-Strings sind die Vertragswerte aus DEC-590 —
        // sie MUESSEN exakt zu den CHECK-Constraints passen, sonst schreibt EF Werte,
        // die die Datenbank ablehnt.
        MapEnum(b, (PersonMapping e) => e.Status, PersonMappingStatusMap);
        MapEnum(b, (PersonMapping e) => e.Confidence, MappingConfidenceMap);
        MapEnum(b, (PersonMapping e) => e.EvidenceKind, MappingEvidenceKindMap);
        MapEnum(b, (Wm.Domain.Sales.Quote e) => e.Status, QuoteStatusMap);   // D1 (ADR-0060)
        MapEnum(b, (Wm.Domain.Sales.Invoice e) => e.Status, InvoiceStatusMap);   // D2 (ADR-0063)
        MapEnum(b, (Wm.Domain.Sales.ServiceContract e) => e.Status, ContractStatusMap);   // ADR-0076
        MapEnum(b, (Wm.Domain.Sales.ServiceContract e) => e.BillingInterval, BillingIntervalMap);
        MapEnum(b, (Wm.Domain.Inventory.MaterialMovement e) => e.Reason, MovementReasonMap);   // D3 (ADR-0066)

        // ProtocolPdf hat kein "Id" — PK ist die ProtocolId (1:1 zum Protokoll).
        b.Entity<ProtocolPdf>().HasKey(p => p.ProtocolId);

        // C1 (ADR-0056): pro-Nutzer-Lesestand — zusammengesetzter PK (Verlauf, Leser),
        // kein "Id" (spiegelt Migration 032 PRIMARY KEY (technician_id, user_id)).
        b.Entity<TechnicianMessageRead>().HasKey(r => new { r.TechnicianId, r.UserId });

        // D1 (ADR-0060): Angebotsmenge = numeric(10,2) (Migration 034).
        b.Entity<Wm.Domain.Sales.QuoteLine>().Property(l => l.Quantity).HasPrecision(10, 2);
        // D2 (ADR-0063): Rechnungsmenge = numeric(10,2) (Migration 036).
        b.Entity<Wm.Domain.Sales.InvoiceLine>().Property(l => l.Quantity).HasPrecision(10, 2);
        // D3 (ADR-0066): Lagermengen = numeric(12,2) (Migration 037).
        b.Entity<Wm.Domain.Inventory.Material>().Property(m => m.Stock).HasPrecision(12, 2);
        b.Entity<Wm.Domain.Inventory.Material>().Property(m => m.MinStock).HasPrecision(12, 2);
        b.Entity<Wm.Domain.Inventory.MaterialMovement>().Property(m => m.Delta).HasPrecision(12, 2);
        // Berechnete Anzeige-Eigenschaft, keine Spalte.
        b.Entity<Wm.Domain.Inventory.Material>().Ignore(m => m.IsLow);

        // AuditLog (Migration 018): id ist bigint GENERATED ALWAYS AS IDENTITY —
        // EF muss beim INSERT auf die id verzichten (serverseitig erzeugt).
        b.Entity<Wm.Domain.Audit.AuditLog>().Property(a => a.Id).ValueGeneratedOnAdd();

        // Asset.updated_at (Migration 024, ADR-0023): beim INSERT setzt die DB den
        // Default now() (ValueGeneratedOnAdd), beim UPDATE schreibt der App-Code den
        // neuen Wert (feldweiser Merge). deleted_at ist ein normales nullable-Feld.
        b.Entity<Asset>().Property(a => a.UpdatedAt).ValueGeneratedOnAdd();

        // Soft-Delete-Filter auf Customer (RLS schützt Tenant, DeletedAt schützt vor
        // Anzeige gelöschter Datensätze — kombiniert mit dem Tenant-Filter in WmDbContext).
        // Hinweis: Der Tenant-QueryFilter wird in WmDbContext gesetzt; hier NICHT
        // überschreiben (nur EIN HasQueryFilter je Entity möglich in EF < 10-multifilter).
        // Deshalb wird Soft-Delete im Customer-Repository-Adapter per WHERE ergänzt,
        // NICHT als zweiter QueryFilter (Doku: siehe CustomerRepository).

        // DB-generierte Werte respektieren: created_at & Defaults setzt die DB.
        // EF soll sie nach INSERT zurücklesen, nicht selbst schreiben.
        foreach (var entity in b.Model.GetEntityTypes())
        {
            var createdAt = entity.FindProperty("CreatedAt");
            if (createdAt is not null)
                createdAt.ValueGenerated = ValueGenerated.OnAdd;   // DB-Default now()
        }

        // (4) FK-Beziehungen OHNE Navigation explizit deklarieren.
        // B3-Befund (Integrationstest, 23503): Die Domäne verzichtet bewusst auf
        // Navigations zu Organization & Co. — ohne deklarierte FKs kennt EF den
        // Abhängigkeitsgraphen nicht und sortiert Inserts innerhalb EINES
        // SaveChanges falsch (asset vor organization). DeleteBehavior spiegelt
        // die Migrationen: überall NO ACTION/Restrict, einzige Ausnahme
        // protocol_item (ON DELETE CASCADE in 008).
        ApplyForeignKeys(b);
    }

    private static void ApplyForeignKeys(ModelBuilder b)
    {
        // organization_id → organization(id): alle Mandanten-Tabellen.
        // (Pflicht-Orgs als ITenantEntity; AssetCategory/Checklist* haben
        // nullable Org für System-Katalog/-Vorlagen.)
        Org<AppUser>(b); Org<RefreshToken>(b); Org<Customer>(b); Org<Property>(b); Org<Room>(b);
        Org<Asset>(b); Org<MaintenancePlan>(b); Org<MaintenanceTask>(b);
        Org<Notification>(b); Org<Protocol>(b); Org<ProtocolItem>(b); Org<ProtocolPdf>(b);
        Org<ProtocolPhoto>(b); Org<Defect>(b);
        Org<AssetCategory>(b); Org<ChecklistTemplate>(b); Org<ChecklistItemTemplate>(b);

        b.Entity<RefreshToken>().HasOne<AppUser>().WithMany()
            .HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Asset>().HasOne<Property>().WithMany()
            .HasForeignKey(a => a.PropertyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Asset>().HasOne<Room>().WithMany()
            .HasForeignKey(a => a.RoomId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Asset>().HasOne<AssetCategory>().WithMany()
            .HasForeignKey(a => a.AssetCategoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MaintenancePlan>().HasOne<Asset>().WithMany()
            .HasForeignKey(p => p.AssetId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MaintenanceTask>().HasOne<MaintenancePlan>().WithMany()
            .HasForeignKey(t => t.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MaintenanceTask>().HasOne<AppUser>().WithMany()
            .HasForeignKey(t => t.AssignedUserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Notification>().HasOne<MaintenanceTask>().WithMany()
            .HasForeignKey(n => n.RelatedTaskId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Notification>().HasOne<Customer>().WithMany()
            .HasForeignKey(n => n.RecipientCustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Protocol>().HasOne<MaintenanceTask>().WithMany()
            .HasForeignKey(p => p.TaskId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Defect>().HasOne<Protocol>().WithMany()
            .HasForeignKey(d => d.ProtocolId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Defect>().HasOne<ProtocolItem>().WithMany()
            .HasForeignKey(d => d.ProtocolItemId).OnDelete(DeleteBehavior.Restrict);

        // C1 (ADR-0056): pro-Nutzer-Lesestand — FKs auf organization + app_user (zweimal:
        // Verlauf-Techniker UND Leser). Ohne Navigation, DeleteBehavior spiegelt Migration 032.
        Org<TechnicianMessageRead>(b);
        b.Entity<TechnicianMessageRead>().HasOne<AppUser>().WithMany()
            .HasForeignKey(r => r.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TechnicianMessageRead>().HasOne<AppUser>().WithMany()
            .HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Restrict);

        // D1 (ADR-0060): Angebote. quote → customer (Restrict); quote_line → quote (Cascade,
        // Migration 034) via Navigation Quote.Lines; quote_line → defect (optional, Restrict).
        Org<Quote>(b); Org<QuoteLine>(b);
        b.Entity<Quote>().HasOne<Customer>().WithMany()
            .HasForeignKey(q => q.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Quote>().HasMany(q => q.Lines).WithOne()
            .HasForeignKey(l => l.QuoteId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<QuoteLine>().HasOne<Defect>().WithMany()
            .HasForeignKey(l => l.SourceDefectId).OnDelete(DeleteBehavior.Restrict);

        // D2 (ADR-0063): Rechnungen. invoice → customer (Restrict); invoice_line → invoice
        // (Cascade, Migration 036) via Navigation Invoice.Lines; invoice → quote (optional, Restrict).
        Org<Invoice>(b); Org<InvoiceLine>(b);
        b.Entity<Invoice>().HasOne<Customer>().WithMany()
            .HasForeignKey(i => i.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Invoice>().HasMany(i => i.Lines).WithOne()
            .HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Invoice>().HasOne<Quote>().WithMany()
            .HasForeignKey(i => i.SourceQuoteId).OnDelete(DeleteBehavior.Restrict);
        // P-10: Vertragsbezug + abgedeckte Periode (Migration 051). Restrict, damit ein Vertrag
        // nicht gelöscht werden kann, solange Belege daran hängen.
        b.Entity<Invoice>().HasOne<Wm.Domain.Sales.ServiceContract>().WithMany()
            .HasForeignKey(i => i.SourceContractId).OnDelete(DeleteBehavior.Restrict);

        // D3 (ADR-0066): Lager. material_movement → material (Restrict; Historie bleibt).
        Org<Wm.Domain.Inventory.Material>(b); Org<Wm.Domain.Inventory.MaterialMovement>(b);
        b.Entity<Wm.Domain.Inventory.MaterialMovement>().HasOne<Wm.Domain.Inventory.Material>().WithMany()
            .HasForeignKey(mv => mv.MaterialId).OnDelete(DeleteBehavior.Restrict);
        // D3b (ADR-0067): invoice_line → material (optional, Restrict).
        b.Entity<InvoiceLine>().HasOne<Wm.Domain.Inventory.Material>().WithMany()
            .HasForeignKey(l => l.SourceMaterialId).OnDelete(DeleteBehavior.Restrict);

        // Navigations-basierte Beziehungen: FK per Konvention korrekt, aber das
        // Löschverhalten muss die DB spiegeln (EF-Default für required wäre Cascade).
        b.Entity<Customer>().HasMany(c => c.Properties).WithOne()
            .HasForeignKey(p => p.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Property>().HasMany(p => p.Rooms).WithOne()
            .HasForeignKey(r => r.PropertyId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ChecklistTemplate>().HasMany(t => t.Items).WithOne()
            .HasForeignKey(i => i.TemplateId).OnDelete(DeleteBehavior.Cascade);   // 006: ON DELETE CASCADE
        b.Entity<Protocol>().HasMany(p => p.Items).WithOne()
            .HasForeignKey(i => i.ProtocolId).OnDelete(DeleteBehavior.Cascade);   // 008: ON DELETE CASCADE
        b.Entity<ProtocolPdf>().HasOne<Protocol>().WithOne()
            .HasForeignKey<ProtocolPdf>(p => p.ProtocolId).OnDelete(DeleteBehavior.Cascade);   // 014: ON DELETE CASCADE
    }

    /// <summary>FK organization_id → organization(id), ohne Navigation (bewusst).</summary>
    private static void Org<TEntity>(ModelBuilder b) where TEntity : class
        => b.Entity<TEntity>().HasOne<Organization>().WithMany()
            .HasForeignKey("OrganizationId").OnDelete(DeleteBehavior.Restrict);

    // ---- Enum-Maps: C# → DB-Text (exakt aus ADR-0005 / CHECK-Constraints) ----
    private static readonly Dictionary<TaskStatus, string> TaskStatusMap = new()
    {
        [TaskStatus.Due] = "due", [TaskStatus.Scheduled] = "scheduled",
        [TaskStatus.Confirmed] = "confirmed", [TaskStatus.InProgress] = "in_progress",
        [TaskStatus.Completed] = "completed", [TaskStatus.Postponed] = "postponed",
        [TaskStatus.Failed] = "failed", [TaskStatus.Cancelled] = "cancelled",
    };
    private static readonly Dictionary<NotificationStatus, string> NotificationStatusMap = new()
    {
        [NotificationStatus.Queued] = "queued", [NotificationStatus.Sending] = "sending",
        [NotificationStatus.Sent] = "sent", [NotificationStatus.Delivered] = "delivered",
        [NotificationStatus.Bounced] = "bounced", [NotificationStatus.Failed] = "failed",
        [NotificationStatus.Blocked] = "blocked",
    };
    private static readonly Dictionary<ProtocolStatus, string> ProtocolStatusMap = new()
    {
        [ProtocolStatus.Draft] = "draft", [ProtocolStatus.Completed] = "completed",
    };
    private static readonly Dictionary<ProtocolItemResult, string> ProtocolItemResultMap = new()
    {
        [ProtocolItemResult.Ok] = "ok", [ProtocolItemResult.Defect] = "defect",
        [ProtocolItemResult.Na] = "na",
    };
    private static readonly Dictionary<DefectSeverity, string> DefectSeverityMap = new()
    {
        [DefectSeverity.Low] = "low", [DefectSeverity.Medium] = "medium",
        [DefectSeverity.High] = "high",
    };
    private static readonly Dictionary<DefectStatus, string> DefectStatusMap = new()
    {
        [DefectStatus.Open] = "open", [DefectStatus.Quoted] = "quoted",
        [DefectStatus.Done] = "done", [DefectStatus.Dismissed] = "dismissed",
    };
    private static readonly Dictionary<ChecklistItemType, string> ChecklistItemTypeMap = new()
    {
        [ChecklistItemType.Check] = "check", [ChecklistItemType.Measurement] = "measurement",
        [ChecklistItemType.Note] = "note",
    };
    private static readonly Dictionary<UserRole, string> UserRoleMap = new()
    {
        [UserRole.Admin] = "admin", [UserRole.Office] = "office",
        [UserRole.Technician] = "technician",
        [UserRole.Geschaeftsfuehrer] = "geschaeftsfuehrer",
        [UserRole.Disponent] = "disponent", [UserRole.Kunde] = "kunde",
    };
    private static readonly Dictionary<PersonMappingStatus, string> PersonMappingStatusMap = new()
    {
        [PersonMappingStatus.Proposed] = "proposed", [PersonMappingStatus.Validated] = "validated",
        [PersonMappingStatus.Active] = "active", [PersonMappingStatus.Disputed] = "disputed",
        [PersonMappingStatus.Dormant] = "dormant", [PersonMappingStatus.Superseded] = "superseded",
        [PersonMappingStatus.Ended] = "ended", [PersonMappingStatus.Misassigned] = "misassigned",
        [PersonMappingStatus.Merged] = "merged", [PersonMappingStatus.Split] = "split",
    };
    private static readonly Dictionary<MappingConfidence, string> MappingConfidenceMap = new()
    {
        [MappingConfidence.Low] = "low", [MappingConfidence.Medium] = "medium",
        [MappingConfidence.High] = "high", [MappingConfidence.Unspecified] = "unspecified",
    };
    private static readonly Dictionary<MappingEvidenceKind, string> MappingEvidenceKindMap = new()
    {
        [MappingEvidenceKind.ManualConfirmation] = "manual_confirmation",
        [MappingEvidenceKind.AdminValidation] = "admin_validation",
        [MappingEvidenceKind.VerifiedUserConfirmation] = "verified_user_confirmation",
        [MappingEvidenceKind.ImportSource] = "import_source",
    };
    private static readonly Dictionary<QuoteStatus, string> QuoteStatusMap = new()
    {
        [QuoteStatus.Draft] = "draft", [QuoteStatus.Sent] = "sent",
        [QuoteStatus.Accepted] = "accepted", [QuoteStatus.Rejected] = "rejected",
    };

    private static readonly Dictionary<InvoiceStatus, string> InvoiceStatusMap = new()
    {
        [InvoiceStatus.Draft] = "draft", [InvoiceStatus.Issued] = "issued",
        [InvoiceStatus.Paid] = "paid", [InvoiceStatus.Cancelled] = "cancelled",
    };

    // Wartungsverträge (ADR-0076).
    private static readonly Dictionary<ContractStatus, string> ContractStatusMap = new()
    {
        [ContractStatus.Draft] = "draft", [ContractStatus.Active] = "active",
        [ContractStatus.Cancelled] = "cancelled", [ContractStatus.Expired] = "expired",
    };
    private static readonly Dictionary<BillingInterval, string> BillingIntervalMap = new()
    {
        [BillingInterval.Monthly] = "monthly", [BillingInterval.Quarterly] = "quarterly",
        [BillingInterval.Yearly] = "yearly",
    };

    private static readonly Dictionary<Wm.Domain.Inventory.MovementReason, string> MovementReasonMap = new()
    {
        [Wm.Domain.Inventory.MovementReason.Purchase] = "purchase",
        [Wm.Domain.Inventory.MovementReason.Consumption] = "consumption",
        [Wm.Domain.Inventory.MovementReason.Correction] = "correction",
    };

    // ---- Helfer ----

    /// <summary>
    /// Baut einen bidirektionalen ValueConverter aus einer C#→DB-Map. Die
    /// Rückrichtung ist strikt: unbekannter DB-Wert wirft (Datenkonsistenz-Signal),
    /// statt still auf den Default zu fallen.
    /// ValueConverter verlangt Expression Trees — dort sind out-Variablen und
    /// throw-Ausdrücke verboten, daher liegt die Logik in ToDb/FromDb (Methoden-
    /// aufrufe sind in Expression Trees erlaubt).
    /// </summary>
    private static ValueConverter<TEnum, string> MapConverter<TEnum>(Dictionary<TEnum, string> map)
        where TEnum : struct, Enum
    {
        var reverse = map.ToDictionary(kv => kv.Value, kv => kv.Key);
        return new ValueConverter<TEnum, string>(
            v => ToDb(map, v),
            s => FromDb(reverse, s));
    }

    private static string ToDb<TEnum>(Dictionary<TEnum, string> map, TEnum v)
        where TEnum : struct, Enum
        => map.TryGetValue(v, out var s)
            ? s
            : throw new InvalidOperationException(
                $"Enum-Wert '{v}' von {typeof(TEnum).Name} hat keinen DB-Textwert — Map in WmModelConfig unvollständig (ADR-0005).");

    private static TEnum FromDb<TEnum>(Dictionary<string, TEnum> reverse, string s)
        where TEnum : struct, Enum
        => reverse.TryGetValue(s, out var e)
            ? e
            : throw new InvalidOperationException(
                $"Unbekannter DB-Wert '{s}' für Enum {typeof(TEnum).Name} — Schema/Code driften auseinander.");

    private static void MapEnum<TEntity, TEnum>(
        ModelBuilder b,
        System.Linq.Expressions.Expression<Func<TEntity, TEnum>> selector,
        Dictionary<TEnum, string> map)
        where TEntity : class where TEnum : struct, Enum
        => b.Entity<TEntity>().Property(selector).HasConversion(MapConverter(map));

    private static void MapEnumNullable<TEntity, TEnum>(
        ModelBuilder b,
        System.Linq.Expressions.Expression<Func<TEntity, TEnum?>> selector,
        Dictionary<TEnum, string> map)
        where TEntity : class where TEnum : struct, Enum
        // Nullable-Enum: EF reicht null grundsätzlich am Converter vorbei
        // (Converter sehen nie null) — der Non-Null-Converter darf direkt auf
        // die nullable Property gelegt werden, NULL bleibt NULL.
        => b.Entity<TEntity>().Property(selector).HasConversion(MapConverter(map));

    /// <summary>PascalCase/camelCase → snake_case. "AssetCategoryId" → "asset_category_id".</summary>
    internal static string ToSnake(string name)
    {
        // Einschübe zwischen Klein→Groß und Groß-Folge→Groß+Klein (Akronyme).
        var s = Regex.Replace(name, "([a-z0-9])([A-Z])", "$1_$2");
        s = Regex.Replace(s, "([A-Z]+)([A-Z][a-z])", "$1_$2");
        return s.ToLowerInvariant();
    }
}
