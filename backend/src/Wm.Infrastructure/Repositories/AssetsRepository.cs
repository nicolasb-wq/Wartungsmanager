using Microsoft.EntityFrameworkCore;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>
/// B6 — CRUD-Adapter für Objekte, Räume, Anlagen, Katalog (Vertrag §3). Alle
/// Entities sind ITenantEntity ⇒ Tenant-QueryFilter + RLS greifen automatisch;
/// FK-Parents werden vor dem Insert geprüft (existiert nicht/fremde Org ⇒ null
/// ⇒ Endpoint 404, statt einer rohen FK-Verletzung als 500).
/// </summary>
public sealed class AssetsRepository(WmDbContext ctx)
{
    // ---- Objekte ----
    public Task<IReadOnlyList<Property>> PropertiesByCustomerAsync(Guid customerId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Property>>(async () => await ctx.Properties.AsNoTracking()
            .Where(p => p.CustomerId == customerId)
            .OrderBy(p => p.Label).ToListAsync(ct), ct);

    public Task<Property?> CreatePropertyAsync(Guid customerId, Property entity, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ctx.Customers.AnyAsync(c => c.Id == customerId && c.DeletedAt == null, ct))
                return null;
            ctx.Properties.Add(entity);
            await ctx.SaveChangesAsync(ct);
            return (Property?)entity;
        }, ct);

    public Task<Property?> UpdatePropertyAsync(Guid id, Property values, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var existing = await ctx.Properties.SingleOrDefaultAsync(p => p.Id == id, ct);
            if (existing is null) return null;
            existing.Label = values.Label;
            existing.Street = values.Street;
            existing.PostalCode = values.PostalCode;
            existing.City = values.City;
            existing.AccessNotes = values.AccessNotes;
            await ctx.SaveChangesAsync(ct);
            return (Property?)existing;
        }, ct);

    // ---- Räume ----
    public Task<IReadOnlyList<Room>> RoomsByPropertyAsync(Guid propertyId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Room>>(async () => await ctx.Rooms.AsNoTracking()
            .Where(r => r.PropertyId == propertyId)
            .OrderBy(r => r.Name).ToListAsync(ct), ct);

    public Task<Room?> CreateRoomAsync(Guid propertyId, string name, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ctx.Properties.AnyAsync(p => p.Id == propertyId, ct))
                return null;
            var room = new Room { PropertyId = propertyId, Name = name.Trim() };
            ctx.Rooms.Add(room);
            await ctx.SaveChangesAsync(ct);
            return (Room?)room;
        }, ct);

    // ---- Anlagen ----
    public Task<IReadOnlyList<Asset>> AssetsByPropertyAsync(Guid propertyId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Asset>>(async () => await ctx.Assets.AsNoTracking()
            .Where(a => a.PropertyId == propertyId)
            .OrderBy(a => a.Label).ToListAsync(ct), ct);

    public Task<Asset?> CreateAssetAsync(Guid propertyId, Asset entity, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ctx.Properties.AnyAsync(p => p.Id == propertyId, ct))
                return null;
            ctx.Assets.Add(entity);
            await ctx.SaveChangesAsync(ct);
            return (Asset?)entity;
        }, ct);

    public Task<Asset?> UpdateAssetAsync(Guid id, Asset values, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var existing = await ctx.Assets.SingleOrDefaultAsync(a => a.Id == id, ct);
            if (existing is null) return null;
            existing.RoomId = values.RoomId;
            existing.AssetCategoryId = values.AssetCategoryId;
            existing.Label = values.Label;
            existing.Manufacturer = values.Manufacturer;
            existing.Model = values.Model;
            existing.SerialNumber = values.SerialNumber;
            existing.InstalledOn = values.InstalledOn;
            await ctx.SaveChangesAsync(ct);
            return (Asset?)existing;
        }, ct);

    // ---- Katalog (System org=NULL + eigene, catalog_read-Policy) ----
    public Task<IReadOnlyList<AssetCategory>> AllCategoriesAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<AssetCategory>>(async () => await ctx.AssetCategories.AsNoTracking()
            .OrderBy(c => c.Name).ToListAsync(ct), ct);
}
