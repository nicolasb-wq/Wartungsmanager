using Microsoft.EntityFrameworkCore;
using Wm.Domain.Messaging;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Repositories;

/// <summary>Eine Nachricht im Büro↔Techniker-Verlauf, angereichert fürs UI (ADR-0052 ④b).</summary>
public sealed record TechnicianMessageView(
    Guid Id, Guid TechnicianId, bool FromTechnician, string SenderName,
    string Body, Guid? RelatedTaskId, string? RelatedTaskLabel,
    DateTimeOffset CreatedAt, bool Read);

/// <summary>
/// ADR-0052 (④b) — Nachrichten-Verlauf je Techniker (beide Richtungen), optional an einen
/// Termin gekoppelt. Reiner Tenant-Scope (RLS + Query-Filter); die Richtung wird aus
/// sender==technician abgeleitet. UPDATE nur für die Lese-Quittung (read_at).
/// </summary>
public sealed class TechnicianMessageRepository(WmDbContext ctx)
{
    public Task<IReadOnlyList<TechnicianMessageView>> GetThreadAsync(
        Guid technicianId, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<TechnicianMessageView>>(async () =>
        {
            var msgs = await ctx.TechnicianMessages.AsNoTracking()
                .Where(m => m.TechnicianId == technicianId)
                .OrderBy(m => m.CreatedAt)
                .Join(ctx.Users.AsNoTracking(), m => m.SenderUserId, u => u.Id,
                    (m, u) => new { M = m, SenderName = u.DisplayName })
                .ToListAsync(ct);

            var labels = await TaskLabelsAsync(
                msgs.Where(x => x.M.RelatedTaskId != null).Select(x => x.M.RelatedTaskId!.Value), ct);

            // C1 (ADR-0056): Lesestände dieses Verlaufs (pro Nutzer). Eine Nachricht gilt als
            // „gelesen", sobald IRGENDJEMAND außer dem Absender bis mindestens zu ihrem
            // Zeitpunkt gelesen hat (deckt beide Richtungen ab; Büro = mehrere mögliche Leser).
            var reads = await ctx.TechnicianMessageReads.AsNoTracking()
                .Where(r => r.TechnicianId == technicianId)
                .Select(r => new { r.UserId, r.LastReadAt })
                .ToListAsync(ct);

            return msgs.Select(x => Map(x.M, x.SenderName, labels,
                reads.Any(r => r.UserId != x.M.SenderUserId && r.LastReadAt >= x.M.CreatedAt))).ToList();
        }, ct);

    public Task<TechnicianMessageView> SendAsync(
        Guid technicianId, Guid senderUserId, string body, Guid? relatedTaskId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var m = new TechnicianMessage
            {
                Id = Guid.NewGuid(), TechnicianId = technicianId, SenderUserId = senderUserId,
                Body = body, RelatedTaskId = relatedTaskId, CreatedAt = DateTimeOffset.UtcNow,
            };
            ctx.TechnicianMessages.Add(m);
            await ctx.SaveChangesAsync(ct);

            var senderName = await ctx.Users.AsNoTracking()
                .Where(u => u.Id == senderUserId).Select(u => u.DisplayName).SingleAsync(ct);
            var labels = await TaskLabelsAsync(
                relatedTaskId is { } tid ? [tid] : Enumerable.Empty<Guid>(), ct);
            return Map(m, senderName, labels, read: false);   // frisch gesendet ⇒ noch ungelesen
        }, ct);

    /// <summary>C1 (ADR-0056): Setzt den Lesestand DIESES Betrachters für den Verlauf auf jetzt
    /// (Upsert). Liefert die Anzahl frisch quittierter Nachrichten (anderer Absender, nach dem
    /// bisherigen Lesestand) — jeder Betrachter hat seinen eigenen Stand.</summary>
    public Task<int> MarkReadAsync(Guid technicianId, Guid viewerUserId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var row = await ctx.TechnicianMessageReads
                .FirstOrDefaultAsync(r => r.TechnicianId == technicianId && r.UserId == viewerUserId, ct);
            var previous = row?.LastReadAt;
            if (row is null)
                ctx.TechnicianMessageReads.Add(new TechnicianMessageRead
                {
                    TechnicianId = technicianId, UserId = viewerUserId, LastReadAt = now,
                });
            else
                row.LastReadAt = now;
            await ctx.SaveChangesAsync(ct);   // Tenant-Interceptor setzt OrganizationId beim INSERT

            return await ctx.TechnicianMessages.AsNoTracking().CountAsync(
                m => m.TechnicianId == technicianId && m.SenderUserId != viewerUserId
                     && m.CreatedAt <= now && (previous == null || m.CreatedAt > previous), ct);
        }, ct);

    /// <summary>Ungelesen für den Betrachter im Verlauf (Nachrichten anderer nach seinem
    /// Lesestand) — ohne zu quittieren.</summary>
    public Task<int> UnreadForViewerAsync(Guid technicianId, Guid viewerUserId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var wm = await ctx.TechnicianMessageReads.AsNoTracking()
                .Where(r => r.TechnicianId == technicianId && r.UserId == viewerUserId)
                .Select(r => (DateTimeOffset?)r.LastReadAt).FirstOrDefaultAsync(ct);
            return await ctx.TechnicianMessages.AsNoTracking().CountAsync(
                m => m.TechnicianId == technicianId && m.SenderUserId != viewerUserId
                     && (wm == null || m.CreatedAt > wm), ct);
        }, ct);

    /// <summary>Je Techniker: Anzahl VOM Techniker gesendeter Nachrichten, die der GEGEBENE
    /// Büro-Betrachter noch nicht gelesen hat (fürs Büro-Badge „hat geantwortet", pro Nutzer).
    /// Nur Techniker mit &gt; 0 erscheinen.</summary>
    public Task<Dictionary<Guid, int>> UnreadFromTechniciansAsync(Guid viewerUserId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var wmByTech = (await ctx.TechnicianMessageReads.AsNoTracking()
                    .Where(r => r.UserId == viewerUserId)
                    .Select(r => new { r.TechnicianId, r.LastReadAt }).ToListAsync(ct))
                .ToDictionary(x => x.TechnicianId, x => x.LastReadAt);
            var msgs = await ctx.TechnicianMessages.AsNoTracking()
                .Where(m => m.SenderUserId == m.TechnicianId)
                .Select(m => new { m.TechnicianId, m.CreatedAt }).ToListAsync(ct);
            return msgs
                .Where(m => !wmByTech.TryGetValue(m.TechnicianId, out var wm) || m.CreatedAt > wm)
                .GroupBy(m => m.TechnicianId)
                .ToDictionary(g => g.Key, g => g.Count());
        }, ct);

    /// <summary>Ist der Termin in der aktuellen Org sichtbar (Query-Filter/RLS)? Verhindert
    /// das Verknüpfen fremder Termine.</summary>
    public Task<bool> TaskVisibleAsync(Guid taskId, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.MaintenanceTasks.AsNoTracking().AnyAsync(t => t.Id == taskId, ct));

    private async Task<Dictionary<Guid, string>> TaskLabelsAsync(
        IEnumerable<Guid> taskIds, CancellationToken ct)
    {
        var ids = taskIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        return await (
            from t in ctx.MaintenanceTasks.AsNoTracking()
            join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
            join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
            join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
            join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
            where ids.Contains(t.Id)
            select new { t.Id, Label = a.Label + " — " + c.DisplayName })
            .ToDictionaryAsync(x => x.Id, x => x.Label, ct);
    }

    private static TechnicianMessageView Map(TechnicianMessage m, string senderName,
        IReadOnlyDictionary<Guid, string> labels, bool read) => new(
        m.Id, m.TechnicianId, m.SenderUserId == m.TechnicianId, senderName,
        m.Body, m.RelatedTaskId,
        m.RelatedTaskId is { } tid && labels.TryGetValue(tid, out var l) ? l : null,
        m.CreatedAt, read);
}
