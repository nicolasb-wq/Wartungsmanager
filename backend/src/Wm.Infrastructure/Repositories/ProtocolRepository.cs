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

public sealed record DefectDraft(string Description, DefectSeverity Severity, bool RepairRecommended);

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

            // Idempotenz je AUFGABE — nicht nur je Client-UUID. Zu einer Wartung gehört GENAU EIN
            // Protokoll. Vorher entstand bei jeder Wiederholung mit FRISCHER UUID ein ZWEITES:
            // die Offline-Outbox mintet beim Start eine neue Client-Id, und `findDraftByTask`
            // (der Weg, über den der Client sonst wiedereinsteigt) liefert nach dem Abschluss
            // nichts mehr. Folgen: ein zweites eingefrorenes „revisionssicheres" Protokoll zur
            // selben Wartung, ein ZWEITER Satz Mängel (doppelte Verkaufschancen) und ein erneut
            // überschriebenes plan.last_completed_on, das den Folgezyklus verschiebt.
            // Der Client kommt damit zurecht: er übernimmt die Id aus der Antwort (startOrResume
            // bzw. der Outbox-Sync schlüsselt die lokalen Prüfpunkte auf die echten um).
            // Der Unique-Index aus Migration 064 ist das zweite, physische Netz.
            var vorhandenId = await ctx.Protocols.AsNoTracking()
                .Where(p => p.TaskId == taskId)
                .Select(p => (Guid?)p.Id)
                .FirstOrDefaultAsync(ct);
            if (vorhandenId is { } vid)
                return ((await LoadAsync(vid, ct))!, false);

            var info = await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                where t.Id == taskId
                select new { t.Status, p.ChecklistTemplateId, a.AssetCategoryId }
            ).SingleOrDefaultAsync(ct);
            if (info is null)
                throw new TaskNotFoundException(taskId);

            // Auf einer TERMINALEN (erledigt/abgesagt/fehlgeschlagen) oder geparkten (verschoben)
            // Aufgabe darf keine Wartung begonnen werden. Sonst entstünde ein Protokoll, dessen
            // Abschluss die Aufgabe unter Umgehung der Zustandsmaschine auf „erledigt" zöge und
            // über plan.last_completed_on den Folgezyklus der Anlage verschöbe. Die Oberfläche
            // blendet den Start-Knopf nur für „erledigt" aus — abgesagte Aufgaben waren startbar.
            // 409 statt stiller Sackgasse; Verschobenes wird erst wieder terminiert.
            if (!TaskStateMachine.CanCompleteByProtocol(info.Status))
                throw new InvalidTransitionException(info.Status, TaskStatus.Completed);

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
                // 025: Fotos hängen jetzt am Prüfpunkt (protocol_photo.protocol_item_id),
                // nicht an einer Item-Spalte — beim Mangel-Entfernen bleiben sie am
                // Prüfpunkt (im PDF ohne Defect unsichtbar; explizit löschbar per DELETE).
            }
            // Freeze-Trigger (008/009) wirft bei abgeschlossenem Protokoll P0001
            // ⇒ DbUpdateException ⇒ Handler ⇒ 409 (Parität zum Mock „eingefroren").
            await ctx.SaveChangesAsync(ct);
            return item;
        }, ct);

    public sealed record PhotoData(byte[] Bytes, string ContentType);

    /// <summary>Prüft, ob der Prüfpunkt zum Protokoll (und damit zur Org via RLS) gehört.</summary>
    private Task<bool> ItemBelongsAsync(Guid protocolId, Guid itemId, CancellationToken ct)
        => ctx.ProtocolItems.AsNoTracking().AnyAsync(i => i.Id == itemId && i.ProtocolId == protocolId, ct);

    /// <summary>025 (1→N, ADR-0022): EIN weiteres Mangelfoto am Prüfpunkt ablegen
    /// (INSERT protocol_photo mit protocol_item_id). Item unbekannt ⇒ null (404).
    /// Nach Abschluss wirft der Foto-Freeze-Trigger (025) P0001 ⇒ 409. Gibt die
    /// neue Foto-Id zurück.</summary>
    public Task<Guid?> AddPhotoAsync(
        Guid protocolId, Guid itemId, byte[] bytes, string contentType, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ItemBelongsAsync(protocolId, itemId, ct))
                return (Guid?)null;
            var photo = new ProtocolPhoto
            {
                Id = Guid.NewGuid(), ProtocolId = protocolId, ProtocolItemId = itemId,
                Bytes = bytes, ContentType = contentType,
            };
            ctx.ProtocolPhotos.Add(photo);
            await ctx.SaveChangesAsync(ct);   // frozen ⇒ Trigger ⇒ DbUpdateException ⇒ 409
            return (Guid?)photo.Id;
        }, ct);

    /// <summary>025: Foto-Ids eines Prüfpunkts (Aufnahmereihenfolge). null-Item ⇒ leer.</summary>
    public Task<IReadOnlyList<Guid>> ListPhotoIdsAsync(Guid protocolId, Guid itemId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Guid>>(async () =>
        {
            if (!await ItemBelongsAsync(protocolId, itemId, ct))
                return [];
            return await ctx.ProtocolPhotos.AsNoTracking()
                .Where(p => p.ProtocolItemId == itemId)
                .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
                .Select(p => p.Id).ToListAsync(ct);
        }, ct);

    /// <summary>025: EIN Foto (bytes) — verifiziert item↔protocol. null ⇒ 404.</summary>
    public Task<PhotoData?> GetPhotoAsync(
        Guid protocolId, Guid itemId, Guid photoId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ItemBelongsAsync(protocolId, itemId, ct))
                return null;
            return await ctx.ProtocolPhotos.AsNoTracking()
                .Where(p => p.Id == photoId && p.ProtocolItemId == itemId)
                .Select(p => new PhotoData(p.Bytes, p.ContentType)).SingleOrDefaultAsync(ct);
        }, ct);

    /// <summary>025: EIN Foto löschen (nur Entwurf; frozen ⇒ Trigger ⇒ 409). true = gelöscht.</summary>
    public Task<bool> DeletePhotoAsync(
        Guid protocolId, Guid itemId, Guid photoId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ItemBelongsAsync(protocolId, itemId, ct))
                return false;
            var photo = await ctx.ProtocolPhotos
                .SingleOrDefaultAsync(p => p.Id == photoId && p.ProtocolItemId == itemId, ct);
            if (photo is null) return false;
            ctx.ProtocolPhotos.Remove(photo);
            await ctx.SaveChangesAsync(ct);   // frozen ⇒ Trigger ⇒ 409
            return true;
        }, ct);

    // ---- ADR-0053 (⑤): Dokumentationsfotos der WARTUNG — optional an einen Prüfpunkt
    //      (Teil aus der Liste) ODER ein freies Teil (partLabel) ODER ganz ohne Teil. ----

    private Task<bool> ProtocolExistsAsync(Guid protocolId, CancellationToken ct)
        => ctx.Protocols.AsNoTracking().AnyAsync(p => p.Id == protocolId, ct);

    /// <summary>Legt ein Wartungs-Foto ab. protocolId unbekannt ⇒ null (404); itemId gesetzt,
    /// aber fremd ⇒ null (422). Frozen ⇒ Trigger ⇒ 409. Gibt die neue Foto-Id zurück.</summary>
    public Task<Guid?> AddProtocolPhotoAsync(
        Guid protocolId, Guid? itemId, string? partLabel, byte[] bytes, string contentType,
        CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (!await ProtocolExistsAsync(protocolId, ct)) return (Guid?)null;
            if (itemId is { } iid && !await ItemBelongsAsync(protocolId, iid, ct)) return (Guid?)null;
            var photo = new ProtocolPhoto
            {
                Id = Guid.NewGuid(), ProtocolId = protocolId, ProtocolItemId = itemId,
                PartLabel = string.IsNullOrWhiteSpace(partLabel) ? null : partLabel.Trim(),
                Bytes = bytes, ContentType = contentType,
            };
            ctx.ProtocolPhotos.Add(photo);
            await ctx.SaveChangesAsync(ct);
            return (Guid?)photo.Id;
        }, ct);

    public sealed record ProtocolPhotoInfo(
        Guid Id, Guid? ItemId, string? ItemLabel, string? PartLabel, DateTimeOffset CreatedAt);

    /// <summary>Alle Fotos der Wartung (Aufnahmereihenfolge), mit Prüfpunkt-Label (falls
    /// zugeordnet) und freiem Teil. Leer, wenn das Protokoll nicht (mehr) sichtbar ist.</summary>
    public Task<IReadOnlyList<ProtocolPhotoInfo>> ListProtocolPhotosAsync(
        Guid protocolId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<ProtocolPhotoInfo>>(async () => await (
                from ph in ctx.ProtocolPhotos.AsNoTracking()
                where ph.ProtocolId == protocolId
                join i in ctx.ProtocolItems.AsNoTracking() on ph.ProtocolItemId equals i.Id into gi
                from i in gi.DefaultIfEmpty()
                orderby ph.CreatedAt, ph.Id
                select new ProtocolPhotoInfo(
                    ph.Id, ph.ProtocolItemId, i != null ? i.Label : null, ph.PartLabel, ph.CreatedAt))
            .ToListAsync(ct), ct);

    /// <summary>EIN Wartungs-Foto (bytes) — verifiziert Foto↔Protokoll. null ⇒ 404.</summary>
    public Task<PhotoData?> GetProtocolPhotoAsync(
        Guid protocolId, Guid photoId, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.ProtocolPhotos.AsNoTracking()
            .Where(p => p.Id == photoId && p.ProtocolId == protocolId)
            .Select(p => new PhotoData(p.Bytes, p.ContentType)).SingleOrDefaultAsync(ct));

    /// <summary>EIN Wartungs-Foto löschen (nur Entwurf; frozen ⇒ Trigger ⇒ 409). true = gelöscht.</summary>
    public Task<bool> DeleteProtocolPhotoAsync(
        Guid protocolId, Guid photoId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var photo = await ctx.ProtocolPhotos
                .SingleOrDefaultAsync(p => p.Id == photoId && p.ProtocolId == protocolId, ct);
            if (photo is null) return false;
            ctx.ProtocolPhotos.Remove(photo);
            await ctx.SaveChangesAsync(ct);   // frozen ⇒ Trigger ⇒ 409
            return true;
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
        // 025: Foto-Ids je Prüfpunkt nachladen (nicht gemappt) — für die N-Foto-Sicht im DTO.
        var itemIds = protocol.Items.Select(i => i.Id).ToList();
        if (itemIds.Count > 0)
        {
            var byItem = (await ctx.ProtocolPhotos.AsNoTracking()
                    .Where(p => p.ProtocolItemId != null && itemIds.Contains(p.ProtocolItemId.Value))
                    .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
                    .Select(p => new { p.ProtocolItemId, p.Id }).ToListAsync(ct))
                .GroupBy(x => x.ProtocolItemId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
            foreach (var it in protocol.Items)
                it.DefectPhotoIds = byItem.TryGetValue(it.Id, out var ids) ? ids : [];
        }
        return protocol;
    }
}
