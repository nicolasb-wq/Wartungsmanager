using Microsoft.EntityFrameworkCore;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>Ergebnis eines feldweisen Asset-Merges (ADR-0023): die zusammengeführte
/// Anlage + Namen der Felder, bei denen ein zwischenzeitlicher Server-Konflikt per
/// LWW aufgelöst wurde. null-Rückgabe der Methode = Anlage nicht (mehr) vorhanden.</summary>
public sealed record AssetMergeOutcome(Asset Asset, IReadOnlyList<string> Conflicts);

/// <summary>Ausgang einer Tombstone-Löschung (ADR-0023).</summary>
public enum AssetDeleteOutcome { Deleted, NotFound, Conflict }

/// <summary>
/// Zweitprüfung Etappe 1 (Z-01) — Ausgang eines Anlagen-Schreibwegs.
/// <c>NotFound</c> = Objekt bzw. Anlage gibt es (für diesen Betrieb) nicht ⇒ 404.
/// <c>UnknownRoom</c>/<c>UnknownCategory</c> = der mitgeschickte Verweis gehört nicht zu diesem
/// Objekt bzw. zu diesem Betrieb ⇒ 422 mit Feldnamen. Beides bewusst UNTERSCHIEDEN, damit ein
/// fremder Verweis nicht mehr geschrieben und ein erfundener nicht mehr als 500 ausgeworfen wird.
/// </summary>
public enum AssetWriteResult { Ok, NotFound, UnknownRoom, UnknownCategory }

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
    // Soft-Delete (ADR-0023): gelöschte Anlagen (deleted_at ≠ null) NICHT auflisten.
    public Task<IReadOnlyList<Asset>> AssetsByPropertyAsync(Guid propertyId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Asset>>(async () => await ctx.Assets.AsNoTracking()
            .Where(a => a.PropertyId == propertyId && a.DeletedAt == null)
            .OrderBy(a => a.Label).ToListAsync(ct), ct);

    /// <summary>
    /// Zweitprüfung Etappe 1 (Z-01) — löst die aus dem Request stammenden Verweise gegen den EIGENEN
    /// Bestand auf, BEVOR sie geschrieben werden.
    ///
    /// Warum das nötig ist: Kein Fremdschlüssel im Schema ist zusammengesetzt (nirgends
    /// FOREIGN KEY (organization_id, …)), und PostgreSQL prüft Fremdschlüssel als Tabellen-Eigentümer,
    /// also UNTER Umgehung von RLS. Eine durchgereichte fremde room_id/asset_category_id landete
    /// daher anstandslos in der Anlage: eine Anlage von Betrieb A verwies auf einen Raum von
    /// Betrieb B (bewiesen in MandantenAngriffTests). Eine ERFUNDENE Id lief ins 23503 und kam als
    /// nacktes 500 heraus — der Statusunterschied „500 = gibt es nirgends" gegen „201 = gibt es bei
    /// jemand anderem" war zugleich ein Existenz-Orakel über fremde Datenbestände.
    ///
    /// Der Raum muss zum ZIEL-OBJEKT gehören (strenger als „gleiche Org" und fachlich richtig: ein
    /// Raum eines anderen Gebäudes ist auch innerhalb des Betriebs falsch). Die Kategorie darf eine
    /// System-Kategorie (organization_id IS NULL) oder eine eigene sein — genau das, was die
    /// catalog_read-Policy sichtbar macht, weshalb die einfache Existenzabfrage hier korrekt ist.
    /// </summary>
    private async Task<AssetWriteResult> CheckRefsAsync(
        Guid propertyId, Guid? roomId, Guid? categoryId, CancellationToken ct)
    {
        if (roomId is { } r && !await ctx.Rooms.AnyAsync(x => x.Id == r && x.PropertyId == propertyId, ct))
            return AssetWriteResult.UnknownRoom;
        if (categoryId is { } c && !await ctx.AssetCategories.AnyAsync(x => x.Id == c, ct))
            return AssetWriteResult.UnknownCategory;
        return AssetWriteResult.Ok;
    }

    public Task<(AssetWriteResult Result, Asset? Asset)> CreateAssetAsync(
        Guid propertyId, Asset entity, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ctx.Properties.AnyAsync(p => p.Id == propertyId, ct))
                return (AssetWriteResult.NotFound, (Asset?)null);
            if (await CheckRefsAsync(propertyId, entity.RoomId, entity.AssetCategoryId, ct) is var bad
                && bad != AssetWriteResult.Ok)
                return (bad, null);
            ctx.Assets.Add(entity);
            await ctx.SaveChangesAsync(ct);
            return (AssetWriteResult.Ok, (Asset?)entity);
        }, ct);

    public Task<(AssetWriteResult Result, Asset? Asset)> UpdateAssetAsync(
        Guid id, Asset values, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var existing = await ctx.Assets.SingleOrDefaultAsync(a => a.Id == id && a.DeletedAt == null, ct);
            if (existing is null) return (AssetWriteResult.NotFound, (Asset?)null);
            // Z-01: Verweise gegen das Objekt DIESER Anlage prüfen (das Objekt selbst wechselt hier nie).
            if (await CheckRefsAsync(existing.PropertyId, values.RoomId, values.AssetCategoryId, ct) is var bad
                && bad != AssetWriteResult.Ok)
                return (bad, null);
            existing.RoomId = values.RoomId;
            existing.AssetCategoryId = values.AssetCategoryId;
            existing.Label = values.Label;
            existing.Manufacturer = values.Manufacturer;
            existing.Model = values.Model;
            existing.SerialNumber = values.SerialNumber;
            existing.InstalledOn = values.InstalledOn;
            existing.UpdatedAt = DateTimeOffset.UtcNow;
            await ctx.SaveChangesAsync(ct);
            return (AssetWriteResult.Ok, (Asset?)existing);
        }, ct);

    // Feldweiser Merge (ADR-0023): NUR die in `changed` genannten Felder anwenden.
    // Je Feld: aktueller Serverwert == base ⇒ Server hat das Feld nicht angefasst ⇒
    // sauber übernehmen. Sonst echter Feldkonflikt ⇒ LWW (editedAt > updated_at ⇒
    // Client gewinnt, sonst Server) + Feld in `conflicts` melden. So mergen disjunkte
    // Edits konfliktfrei, und nur „beide ändern DASSELBE Feld" ist ein Konflikt.
    public Task<(AssetWriteResult Result, AssetMergeOutcome? Outcome)> UpdateAssetMergeAsync(
        Guid id, IReadOnlyCollection<string> changed, Asset baseV, Asset patchV,
        DateTimeOffset editedAt, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var e = await ctx.Assets.SingleOrDefaultAsync(a => a.Id == id && a.DeletedAt == null, ct);
            if (e is null) return (AssetWriteResult.NotFound, (AssetMergeOutcome?)null);

            // Z-01: auch der Offline-Weg prüft seine Verweise — und zwar nur die, die er wirklich
            // ändern will (ein Patch ohne roomId darf nicht am unveränderten Bestand scheitern).
            if (await CheckRefsAsync(
                    e.PropertyId,
                    changed.Contains("roomId") ? patchV.RoomId : null,
                    changed.Contains("categoryId") ? patchV.AssetCategoryId : null,
                    ct) is var bad && bad != AssetWriteResult.Ok)
                return (bad, null);

            var conflicts = new List<string>();
            var serverNewer = e.UpdatedAt > editedAt;   // Tiebreak bei Feldkonflikt
            var touched = false;

            bool Apply<T>(string name, Func<Asset, T> get, Action<Asset, T> set)
            {
                if (!changed.Contains(name)) return false;
                var cur = get(e);
                var cmp = EqualityComparer<T>.Default;
                if (!cmp.Equals(cur, get(baseV)))   // Server hat dieses Feld auch geändert
                {
                    conflicts.Add(name);
                    if (serverNewer) return false;   // Server gewinnt ⇒ Feld unverändert
                }
                set(e, get(patchV));
                return true;
            }

            var any =
                Apply("label", a => a.Label, (a, v) => a.Label = v)
              | Apply("roomId", a => a.RoomId, (a, v) => a.RoomId = v)
              | Apply("categoryId", a => a.AssetCategoryId, (a, v) => a.AssetCategoryId = v)
              | Apply("manufacturer", a => a.Manufacturer, (a, v) => a.Manufacturer = v)
              | Apply("model", a => a.Model, (a, v) => a.Model = v)
              | Apply("serialNumber", a => a.SerialNumber, (a, v) => a.SerialNumber = v)
              | Apply("installedOn", a => a.InstalledOn, (a, v) => a.InstalledOn = v);
            touched = any;

            if (touched)
            {
                e.UpdatedAt = DateTimeOffset.UtcNow;
                await ctx.SaveChangesAsync(ct);
            }
            return (AssetWriteResult.Ok, (AssetMergeOutcome?)new AssetMergeOutcome(e, conflicts));
        }, ct);

    // Tombstone-Löschung (ADR-0023): wurde die Anlage seit baseUpdatedAt serverseitig
    // geändert ⇒ Löschkonflikt (nicht still eine neuere Version löschen). Sonst Soft-Delete.
    public Task<AssetDeleteOutcome> DeleteAssetAsync(
        Guid id, DateTimeOffset? baseUpdatedAt, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var e = await ctx.Assets.SingleOrDefaultAsync(a => a.Id == id && a.DeletedAt == null, ct);
            if (e is null) return AssetDeleteOutcome.NotFound;
            if (baseUpdatedAt is { } b && e.UpdatedAt > b) return AssetDeleteOutcome.Conflict;
            e.DeletedAt = DateTimeOffset.UtcNow;
            // Review-Fix F12: Verknüpfungen zu Wartungsverträgen entfernen — sonst blieben verwaiste
            // Zeilen (Anlage aus der Abdeckung verschwunden, aber Link bleibt) für immer liegen.
            await ctx.ServiceContractAssets.Where(l => l.AssetId == id).ExecuteDeleteAsync(ct);
            // v2-Fund V2-6: den Wartungsplan der Anlage deaktivieren. Sonst liefert
            // ActivePlanIdsAsync ihn weiter, und der Generierungs-Job legt Nacht für Nacht neue
            // Wartungsaufgaben für eine GELÖSCHTE Anlage an (die dann in der Büroliste auftauchen).
            await ctx.MaintenancePlans.Where(p => p.AssetId == id && p.IsActive)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, false), ct);
            await ctx.SaveChangesAsync(ct);
            return AssetDeleteOutcome.Deleted;
        }, ct);

    // ---- Katalog (System org=NULL + eigene, catalog_read-Policy) ----
    public Task<IReadOnlyList<AssetCategory>> AllCategoriesAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<AssetCategory>>(async () => await ctx.AssetCategories.AsNoTracking()
            .OrderBy(c => c.Name).ToListAsync(ct), ct);
}
