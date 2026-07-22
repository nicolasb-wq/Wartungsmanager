using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Persistence;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Repositories;

/// <summary>Partieller Item-Patch (Vertrag §6): nur present-markierte Felder werden gesetzt.</summary>
public sealed record ItemPatch(
    bool HasResult, ProtocolItemResult? Result,
    bool HasMeasuredValue, decimal? MeasuredValue,
    bool HasNote, string? Note,
    bool HasDefect, DefectDraft? Defect);

public sealed record DefectDraft(string Description, DefectSeverity Severity,
    bool RepairRecommended, string? PhotoDataUrl);

/// <summary>
/// B6 §6 — Protokoll-Datenzugriffe: Start (idempotent per Client-UUID,
/// Checklisten-Vorlage instanziiert), Get, Draft-Wiedereinstieg, Item-Patch
/// (idempotent; nach Abschluss blockt der DB-Freeze-Trigger ⇒ 409).
/// Der Abschluss selbst liegt im ProtocolCompletionService (+ B4-Adapter).
/// </summary>
public sealed class ProtocolRepository(WmDbContext ctx)
{
    public Task<(Protocol Protocol, bool Created)> StartAsync(
        Guid taskId, Guid protocolId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Idempotenz: dieselbe Client-UUID ⇒ dasselbe Protokoll zurück (200, nicht 201).
            var existing = await LoadAsync(protocolId, ct);
            if (existing is not null)
                return (existing, false);

            var info = await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                where t.Id == taskId
                select new { t.Status, p.ChecklistTemplateId, a.AssetCategoryId }
            ).SingleOrDefaultAsync(ct);
            if (info is null)
                throw new TaskNotFoundException(taskId);

            // Vorlage: Plan-Override ?? Katalog-Default der Anlagenkategorie (Migration 006).
            var templateId = info.ChecklistTemplateId;
            if (templateId is null && info.AssetCategoryId is { } catId)
                templateId = await ctx.AssetCategories.AsNoTracking()
                    .Where(c => c.Id == catId)
                    .Select(c => c.DefaultChecklistTemplateId)
                    .SingleOrDefaultAsync(ct);

            var protocol = new Protocol
            {
                Id = protocolId, TaskId = taskId, Status = ProtocolStatus.Draft,
                StartedAt = DateTimeOffset.UtcNow,
            };
            if (templateId is { } tid)
            {
                var templateItems = await ctx.ChecklistItemTemplates.AsNoTracking()
                    .Where(i => i.TemplateId == tid)
                    .OrderBy(i => i.Position).ToListAsync(ct);
                foreach (var ti in templateItems)
                    protocol.Items.Add(new ProtocolItem
                    {
                        Id = Guid.NewGuid(), Position = ti.Position, Label = ti.Label,
                        ItemType = ti.ItemType, Unit = ti.Unit,
                    });
            }
            ctx.Protocols.Add(protocol);
            await ctx.SaveChangesAsync(ct);   // Interceptor setzt OrganizationId auf Protocol + Items

            // Aufgabe → in Arbeit, WENN der Übergang laut Zustandsmaschine erlaubt ist
            // (scheduled/confirmed). Für andere Stati (z. B. spontaner due-Einsatz)
            // bleibt der Status unverändert — der Start bricht nie ab (Mock startet immer).
            if (TaskStateMachine.CanTransition(info.Status, TaskStatus.InProgress))
                await ctx.MaintenanceTasks.Where(t => t.Id == taskId)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TaskStatus.InProgress), ct);

            return (protocol, true);
        }, ct);

    /// <summary>
    /// Offline-Start (Stufe-2-Härtung): liefert die Checklisten-Vorlage einer
    /// Aufgabe — GENAU die Prüfpunkte, die <see cref="StartAsync"/> anlegen würde
    /// (Position/Label/Typ/Einheit), damit der Client offline das Gerüst baut. Keine
    /// Item-Ids: die vergibt der Server erst beim echten Start; die Zuordnung der
    /// offline erfassten Werte läuft beim Sync über die Position. Aufgabe unbekannt
    /// ⇒ TaskNotFoundException (404); kein Template ⇒ leere Liste.
    /// </summary>
    public Task<IReadOnlyList<ChecklistItemTemplate>> GetChecklistForTaskAsync(
        Guid taskId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var info = await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                where t.Id == taskId
                select new { p.ChecklistTemplateId, a.AssetCategoryId }
            ).SingleOrDefaultAsync(ct);
            if (info is null)
                throw new TaskNotFoundException(taskId);

            var templateId = info.ChecklistTemplateId;
            if (templateId is null && info.AssetCategoryId is { } catId)
                templateId = await ctx.AssetCategories.AsNoTracking()
                    .Where(c => c.Id == catId)
                    .Select(c => c.DefaultChecklistTemplateId)
                    .SingleOrDefaultAsync(ct);

            if (templateId is not { } tid)
                return (IReadOnlyList<ChecklistItemTemplate>)[];

            return await ctx.ChecklistItemTemplates.AsNoTracking()
                .Where(i => i.TemplateId == tid)
                .OrderBy(i => i.Position)
                .ToListAsync(ct);
        }, ct);

    public Task<Protocol?> GetAsync(Guid protocolId, CancellationToken ct = default)
        => ctx.InTxAsync(() => LoadAsync(protocolId, ct), ct);

    public Task<Protocol?> FindDraftByTaskAsync(Guid taskId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var id = await ctx.Protocols.AsNoTracking()
                .Where(p => p.TaskId == taskId && p.Status == ProtocolStatus.Draft)
                .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
            return id is { } pid ? await LoadAsync(pid, ct) : null;
        }, ct);

    public Task<ProtocolItem?> PatchItemAsync(
        Guid protocolId, Guid itemId, ItemPatch patch, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var item = await ctx.ProtocolItems
                .SingleOrDefaultAsync(i => i.Id == itemId && i.ProtocolId == protocolId, ct);
            if (item is null)
                return null;

            if (patch.HasResult) item.Result = patch.Result;
            if (patch.HasMeasuredValue) item.MeasuredValue = patch.MeasuredValue;
            if (patch.HasNote) item.Note = patch.Note;
            if (patch.HasDefect)
            {
                item.DefectDescription = patch.Defect?.Description;
                item.DefectSeverity = patch.Defect?.Severity;
                item.DefectRepairRecommended = patch.Defect?.RepairRecommended ?? false;
                item.DefectPhotoDataUrl = patch.Defect?.PhotoDataUrl;   // Alt-Weg: Foto mit-patchen/löschen
                if (patch.Defect is null) item.DefectPhotoId = null;    // Mangel entfernt ⇒ Binär-Foto-Ref weg
            }
            // Freeze-Trigger (008/009) wirft bei abgeschlossenem Protokoll P0001
            // ⇒ DbUpdateException ⇒ Handler ⇒ 409 (Parität zum Mock „eingefroren").
            await ctx.SaveChangesAsync(ct);
            return item;
        }, ct);

    public sealed record PhotoData(byte[] Bytes, string ContentType);

    /// <summary>ADR-0022: Mangelfoto BINÄR am Prüfpunkt ablegen (eigene Zeile) und die
    /// Ref am protocol_item setzen — beides in EINER Transaktion (frozen ⇒ der Trigger
    /// wirft P0001 ⇒ 409, das Foto wird dann nicht verwaist). Aufgabe/Item unbekannt
    /// ⇒ null (404). Gibt die neue Foto-Id zurück.</summary>
    public Task<Guid?> SavePhotoAsync(
        Guid protocolId, Guid itemId, byte[] bytes, string contentType, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var item = await ctx.ProtocolItems
                .SingleOrDefaultAsync(i => i.Id == itemId && i.ProtocolId == protocolId, ct);
            if (item is null)
                return (Guid?)null;

            var photo = new ProtocolPhoto { Id = Guid.NewGuid(), Bytes = bytes, ContentType = contentType };
            ctx.ProtocolPhotos.Add(photo);
            await ctx.SaveChangesAsync(ct);   // ZUERST das Foto (FK-Ziel) — die Relation
                                              // ist in EF nicht modelliert, sonst würde die
                                              // Item-UPDATE vor dem Foto-INSERT laufen (FK-Fehler).
            item.DefectPhotoId = photo.Id;
            await ctx.SaveChangesAsync(ct);   // dann die Ref; frozen ⇒ Trigger ⇒ 409 (rollt beides zurück)
            return photo.Id;
        }, ct);

    /// <summary>Binärfoto eines Prüfpunkts (Entwurf-Ref am protocol_item). null ⇒ 404.</summary>
    public Task<PhotoData?> GetPhotoAsync(Guid protocolId, Guid itemId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var photoId = await ctx.ProtocolItems.AsNoTracking()
                .Where(i => i.Id == itemId && i.ProtocolId == protocolId)
                .Select(i => i.DefectPhotoId).SingleOrDefaultAsync(ct);
            if (photoId is not { } pid)
                return null;
            return await ctx.ProtocolPhotos.AsNoTracking()
                .Where(p => p.Id == pid)
                .Select(p => new PhotoData(p.Bytes, p.ContentType)).SingleOrDefaultAsync(ct);
        }, ct);

    /// <summary>Lädt das Protokoll-Aggregat inkl. Items (nach Position sortiert).</summary>
    private async Task<Protocol?> LoadAsync(Guid protocolId, CancellationToken ct)
    {
        var protocol = await ctx.Protocols.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == protocolId, ct);
        if (protocol is null)
            return null;
        protocol.Items = await ctx.ProtocolItems.AsNoTracking()
            .Where(i => i.ProtocolId == protocolId)
            .OrderBy(i => i.Position).ToListAsync(ct);
        return protocol;
    }
}
