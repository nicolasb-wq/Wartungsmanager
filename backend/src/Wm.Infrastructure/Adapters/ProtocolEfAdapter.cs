using Microsoft.EntityFrameworkCore;
using Wm.Domain.Documents.Application;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Persistence;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Adapters;

/// <summary>
/// B4: EF-Adapter für IProtocolPort — der heikelste Schreibpfad des Systems.
/// CompleteAsync friert Protokoll + Task + Plan in EINER Transaktion ein.
/// Der ProtocolCompletionService löst Idempotenz LESEND (GetState davor);
/// ein ECHTER paralleler Doppel-Complete landet hier: das UPDATE filtert auf
/// status=draft, der Verlierer der Race sieht 0 Zeilen (READ COMMITTED wartet
/// auf den Gewinner, re-evaluiert das WHERE) und wirft — B6 übersetzt in 409.
/// Der Freeze-Trigger (008/009) bleibt als physisch letzte Instanz darunter.
/// </summary>
public sealed class ProtocolEfAdapter(WmDbContext ctx) : IProtocolPort
{
    public Task<ProtocolState?> GetStateAsync(Guid protocolId, CancellationToken ct = default)
        => ctx.InTxAsync(() => (
            from p in ctx.Protocols.AsNoTracking()
            join t in ctx.MaintenanceTasks.AsNoTracking() on p.TaskId equals t.Id
            where p.Id == protocolId
            select new ProtocolState(p.Id, p.TaskId, t.PlanId, p.Status, p.ContentHash,
                p.ContentHashVersion, p.SignerName, p.SignatureDataUrl, p.CustomerAbsent,
                p.AnonymizedAt)
        ).SingleOrDefaultAsync(ct), ct);

    public Task<ProtocolHashInput> GetHashInputAsync(
        Guid protocolId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // ToContent() ist die EINE Kanonisierungs-Wahrheit (AP 7.3) — Entities
            // materialisieren und in-memory mappen statt Projektion duplizieren.
            var items = await ctx.ProtocolItems.AsNoTracking()
                .Where(i => i.ProtocolId == protocolId)
                .OrderBy(i => i.Position)
                .ToListAsync(ct);

            // Fotos gehören zum eingefrorenen Inhalt (Freeze-Trigger 025/056), also in
            // den Nachweis. Gehasht werden die BILDBYTES: „welches Foto hing dran" allein
            // würde einen Austausch des Bildinhalts unter derselben Id nicht bezeugen.
            // Die Prüfpunkt-Zuordnung wandert als POSITION in den Hash (nicht als Id) —
            // Positionen sind das, was Dokument und Kunde sehen.
            // Die Bytes wandern dafür einmal durch den Speicher — dieselbe Last, die der
            // PDF-Renderer ohnehin trägt, und je Foto auf 2 MB gedeckelt (Upload-Grenze).
            var positionByItemId = items.ToDictionary(i => i.Id, i => i.Position);
            var photos = await ctx.ProtocolPhotos.AsNoTracking()
                .Where(p => p.ProtocolId == protocolId)
                .Select(p => new { p.Id, p.ProtocolItemId, p.PartLabel, p.ContentType, p.Bytes })
                .ToListAsync(ct);

            var photoContents = photos
                .Select(p => new ProtocolHash.ProtocolPhotoContent(
                    p.Id,
                    p.ProtocolItemId is { } iid && positionByItemId.TryGetValue(iid, out var pos)
                        ? (int?)pos : null,
                    p.PartLabel,
                    p.ContentType,
                    ProtocolHash.Sha256Hex(p.Bytes)))
                .ToList();

            return new ProtocolHashInput(
                items.Select(i => i.ToContent()).ToList(), photoContents);
        }, ct);

    public Task CompleteAsync(Guid protocolId, string contentHash, int contentHashVersion,
        string? signerName, string? signatureDataUrl, bool customerAbsent, Guid taskId, Guid planId,
        DateOnly completedOn, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Unterschrift im SELBEN draft→completed-UPDATE (OLD.status='draft' ⇒
            // Freeze-Trigger lässt es durch; danach ist auch das Bild eingefroren).
            var frozen = await ctx.Protocols
                .Where(p => p.Id == protocolId && p.Status == ProtocolStatus.Draft)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.Status, ProtocolStatus.Completed)
                    .SetProperty(p => p.ContentHash, contentHash)
                    // Regelfassung MIT dem Hash schreiben — ohne sie wäre beim späteren
                    // Nachrechnen nicht mehr bestimmbar, nach welchen Regeln er entstand.
                    .SetProperty(p => p.ContentHashVersion, contentHashVersion)
                    .SetProperty(p => p.SignerName, signerName)
                    .SetProperty(p => p.SignatureDataUrl, signatureDataUrl)
                    .SetProperty(p => p.CustomerAbsent, customerAbsent)
                    .SetProperty(p => p.CompletedAt, DateTimeOffset.UtcNow), ct);
            if (frozen == 0)
                // Race-Verlierer: der Handler übersetzt das in 409 (nicht 500).
                throw new ProtocolNotDraftException(protocolId);

            // Der Abschluss setzt die Aufgabe auf „erledigt" — das MUSS die Zustandsmaschine
            // achten. Vorher lief das UPDATE ohne Status-Filter, sodass der Protokollweg den
            // Lebenszyklus komplett umging: eine ABGESAGTE (oder fehlgeschlagene) Aufgabe wurde
            // zu „erledigt", und schlimmer — unten wird plan.last_completed_on gesetzt, was den
            // gesamten Folgezyklus der Anlage verschiebt. Erreichbar war das real, weil weder
            // der Protokollstart noch die Oberfläche terminale Aufgaben aussperrten.
            // Der Status-Filter im UPDATE ist zugleich die TOCTOU-sichere Durchsetzung.
            var taskStatus = await ctx.MaintenanceTasks.AsNoTracking()
                .Where(t => t.Id == taskId)
                .Select(t => (TaskStatus?)t.Status)
                .SingleOrDefaultAsync(ct);
            if (taskStatus is null)
                throw new InvalidOperationException(
                    $"Aufgabe {taskId} zum Protokoll {protocolId} nicht gefunden — Transaktion wird zurückgerollt.");
            if (!TaskStateMachine.CanCompleteByProtocol(taskStatus.Value))
                throw new InvalidTransitionException(taskStatus.Value, TaskStatus.Completed);

            var taskDone = await ctx.MaintenanceTasks
                .Where(t => t.Id == taskId && TaskStateMachine.CompletableByProtocol.Contains(t.Status))
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TaskStatus.Completed), ct);
            if (taskDone == 0)
                // Nebenläufig terminal geworden (z. B. zwischenzeitlich abgesagt) ⇒ 409, kein 500.
                throw new InvalidTransitionException(taskStatus.Value, TaskStatus.Completed);

            var planTouched = await ctx.MaintenancePlans
                .Where(p => p.Id == planId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastCompletedOn, completedOn), ct);
            if (planTouched == 0)
                throw new InvalidOperationException(
                    $"Plan {planId} zum Protokoll {protocolId} nicht gefunden — Transaktion wird zurückgerollt.");

            // B6 §6: Mangel-Entwürfe der Prüfpunkte (Migration 012) zu echten
            // Verkaufschancen materialisieren (Parität Mock: complete erzeugt Defects).
            // defect ist eine eigene Tabelle ⇒ kein Freeze-Trigger; SELECT auf das
            // bereits eingefrorene protocol_item ist erlaubt. OrganizationId setzt
            // der SaveChanges-Interceptor.
            var drafts = await ctx.ProtocolItems.AsNoTracking()
                .Where(i => i.ProtocolId == protocolId && i.DefectDescription != null)
                .Select(i => new { i.Id, i.DefectDescription, i.DefectSeverity,
                    i.DefectRepairRecommended })
                .ToListAsync(ct);
            foreach (var d in drafts)
                ctx.Defects.Add(new Defect
                {
                    Id = Guid.NewGuid(), ProtocolId = protocolId, ProtocolItemId = d.Id,
                    Description = d.DefectDescription!, Severity = d.DefectSeverity ?? DefectSeverity.Medium,
                    RepairRecommended = d.DefectRepairRecommended,
                    // 025: Fotos hängen am geteilten Prüfpunkt (protocol_photo.protocol_item_id
                    // == Defect.ProtocolItemId) — keine Foto-Ref am Defect zu materialisieren.
                    Status = DefectStatus.Open,
                });
            if (drafts.Count > 0)
                await ctx.SaveChangesAsync(ct);
        }, ct);
}
