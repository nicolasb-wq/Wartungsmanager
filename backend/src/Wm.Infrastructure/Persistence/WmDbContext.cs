using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Wm.Domain.Assets;
using Wm.Domain.Common;
using Wm.Domain.Crm;
using Wm.Domain.Identity;
using Wm.Domain.Maintenance;
using Wm.Domain.Messaging;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Persistence;

/// <summary>
/// AP 1.2 Schritte 4+5:
///  * Global Query Filter auf allen ITenantEntity — RLS schützt die Daten,
///    der Filter macht den C#-Code einfacher und liefert bessere Dev-Fehlermeldungen.
///  * SaveChanges-Interceptor setzt OrganizationId automatisch — Vergessen unmöglich.
/// Snake_case-Namenskonvention via UseSnakeCaseNamingConvention (Paket
/// EFCore.NamingConventions) ODER explizite ToTable/HasColumnName-Konfiguration —
/// Entscheidung beim ersten Restore treffen (ADR ergänzen).
/// </summary>
public class WmDbContext(DbContextOptions<WmDbContext> options, ITenantContext tenant)
    : DbContext(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<AssetCategory> AssetCategories => Set<AssetCategory>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<MaintenancePlan> MaintenancePlans => Set<MaintenancePlan>();
    public DbSet<MaintenanceTask> MaintenanceTasks => Set<MaintenanceTask>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<TechnicianMessage> TechnicianMessages => Set<TechnicianMessage>();
    public DbSet<TechnicianMessageRead> TechnicianMessageReads => Set<TechnicianMessageRead>();
    public DbSet<ChecklistTemplate> ChecklistTemplates => Set<ChecklistTemplate>();
    public DbSet<ChecklistItemTemplate> ChecklistItemTemplates => Set<ChecklistItemTemplate>();
    /// <summary>CC-1 (Migration 067): Konto→Person-Mapping. Wird von KEINEM
    /// Autorisierungspfad gelesen — ein Mapping erzeugt keine Berechtigung (DEC-590).</summary>
    public DbSet<Wm.Domain.Identity.PersonMapping> PersonMappings => Set<Wm.Domain.Identity.PersonMapping>();
    public DbSet<Protocol> Protocols => Set<Protocol>();
    public DbSet<ProtocolItem> ProtocolItems => Set<ProtocolItem>();
    public DbSet<ProtocolPdf> ProtocolPdfs => Set<ProtocolPdf>();
    public DbSet<ProtocolPhoto> ProtocolPhotos => Set<ProtocolPhoto>();
    public DbSet<Defect> Defects => Set<Defect>();
    public DbSet<Wm.Domain.Audit.AuditLog> AuditLogs => Set<Wm.Domain.Audit.AuditLog>();
    public DbSet<Wm.Domain.Sales.Quote> Quotes => Set<Wm.Domain.Sales.Quote>();
    public DbSet<Wm.Domain.Sales.QuoteLine> QuoteLines => Set<Wm.Domain.Sales.QuoteLine>();
    public DbSet<Wm.Domain.Sales.Invoice> Invoices => Set<Wm.Domain.Sales.Invoice>();
    public DbSet<Wm.Domain.Sales.InvoiceLine> InvoiceLines => Set<Wm.Domain.Sales.InvoiceLine>();
    public DbSet<Wm.Domain.Sales.InvoicePayment> InvoicePayments => Set<Wm.Domain.Sales.InvoicePayment>();
    public DbSet<Wm.Domain.Sales.ServiceContract> ServiceContracts => Set<Wm.Domain.Sales.ServiceContract>();
    public DbSet<Wm.Domain.Sales.ServiceContractAsset> ServiceContractAssets => Set<Wm.Domain.Sales.ServiceContractAsset>();
    public DbSet<Wm.Domain.Inventory.Material> Materials => Set<Wm.Domain.Inventory.Material>();
    public DbSet<Wm.Domain.Inventory.MaterialMovement> MaterialMovements => Set<Wm.Domain.Inventory.MaterialMovement>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // B2: snake_case-Namen, Singular-Tabellen, ADR-0005-Enum-String-Mapping.
        // MUSS vor dem Query-Filter laufen (arbeitet auf denselben EntityTypes).
        WmModelConfig.Apply(modelBuilder);

        // Global Query Filter automatisch für alle ITenantEntity registrieren:
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(ITenantEntity).IsAssignableFrom(entityType.ClrType))
            {
                var method = typeof(WmDbContext)
                    .GetMethod(nameof(ApplyTenantFilter),
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .MakeGenericMethod(entityType.ClrType);
                method.Invoke(this, [modelBuilder]);
            }
        }
    }

    private void ApplyTenantFilter<TEntity>(ModelBuilder builder) where TEntity : class, ITenantEntity
        => builder.Entity<TEntity>()
                  .HasQueryFilter(e => e.OrganizationId == tenant.RequiredOrganizationId);
}

/// <summary>AP 1.2 Schritt 5: OrganizationId auf neuen Entities automatisch setzen.</summary>
public sealed class TenantSaveChangesInterceptor(ITenantContext tenant) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } ctx)
        {
            foreach (var entry in ctx.ChangeTracker.Entries<ITenantEntity>())
            {
                if (entry.State == EntityState.Added && entry.Entity.OrganizationId == Guid.Empty)
                    entry.Entity.OrganizationId = tenant.RequiredOrganizationId;
            }
        }
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
