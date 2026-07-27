using Microsoft.EntityFrameworkCore;
using Wm.Domain.Documents;
using Wm.Domain.Documents.Application;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Pdf;

/// <summary>Protokoll ist noch nicht abgeschlossen ⇒ kein PDF (Endpoint 409).</summary>
public sealed class ProtocolNotCompletedException(Guid id)
    : Exception($"Protokoll {id} ist noch nicht abgeschlossen — kein PDF verfügbar.");

/// <summary>
/// C2 — orchestriert PDF-Abruf: Cache lesen, sonst Model aus der DB bauen,
/// ProtocolHtmlDocument.Render (Domäne), Chromium-Rendering, im protocol_pdf
/// cachen. Das abgeschlossene Protokoll ist eingefroren ⇒ Cache nie stale.
/// </summary>
public sealed class ProtocolPdfService(WmDbContext ctx, IProtocolPdfRenderer renderer)
{
    public Task<byte[]> GetOrRenderAsync(Guid protocolId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var cached = await ctx.ProtocolPdfs.AsNoTracking()
                .Where(p => p.ProtocolId == protocolId)
                .Select(p => p.PdfBytes).SingleOrDefaultAsync(ct);
            if (cached is not null)
                return cached;

            var head = await (
                from p in ctx.Protocols.AsNoTracking()
                join t in ctx.MaintenanceTasks.AsNoTracking() on p.TaskId equals t.Id
                join pl in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals pl.Id
                join a in ctx.Assets.AsNoTracking() on pl.AssetId equals a.Id
                join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
                join o in ctx.Organizations.AsNoTracking() on p.OrganizationId equals o.Id
                where p.Id == protocolId
                select new
                {
                    p.Status, p.ContentHash, p.SignerName, p.SignatureDataUrl, p.CustomerAbsent, p.CompletedAt,
                    OrgName = o.Name, CustomerName = c.DisplayName,
                    c.Street, c.PostalCode, c.City,
                    AssetLabel = a.Label, PropCity = pr.City, PropStreet = pr.Street, PropPlz = pr.PostalCode,
                    TechId = t.AssignedUserId,
                }).SingleOrDefaultAsync(ct);

            if (head is null)
                throw new ProtocolNotFoundException(protocolId);
            if (head.Status != ProtocolStatus.Completed)
                throw new ProtocolNotCompletedException(protocolId);

            var techName = head.TechId is { } tid
                ? await ctx.Users.AsNoTracking().Where(u => u.Id == tid)
                    .Select(u => u.DisplayName).SingleOrDefaultAsync(ct)
                : null;

            var items = await ctx.ProtocolItems.AsNoTracking()
                .Where(i => i.ProtocolId == protocolId).OrderBy(i => i.Position).ToListAsync(ct);
            var defects = await ctx.Defects.AsNoTracking()
                .Where(d => d.ProtocolId == protocolId).ToListAsync(ct);
            // 025 (ADR-0022, 1→N): mehrere Binärfotos je Mangel über den geteilten
            // Prüfpunkt (protocol_item_id). In Aufnahmereihenfolge für den Renderer.
            var defectItemIds = defects.Where(d => d.ProtocolItemId is not null)
                .Select(d => d.ProtocolItemId!.Value).ToList();
            var photosByItem = defectItemIds.Count == 0
                ? new Dictionary<Guid, List<ProtocolPhoto>>()
                : (await ctx.ProtocolPhotos.AsNoTracking()
                        .Where(p => p.ProtocolItemId != null && defectItemIds.Contains(p.ProtocolItemId.Value))
                        .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(ct))
                    .GroupBy(p => p.ProtocolItemId!.Value).ToDictionary(g => g.Key, g => g.ToList());

            var model = new ProtocolHtmlDocument.Model(
                OrgName: head.OrgName,
                Logo: null,
                CustomerName: head.CustomerName,
                CustomerAddress: JoinAddress(head.Street, head.PostalCode, head.City),
                AssetLabel: head.AssetLabel,
                AssetLocation: JoinAddress(head.PropStreet, head.PropPlz, head.PropCity),
                TechnicianName: string.IsNullOrWhiteSpace(techName) ? "—" : techName!,
                CompletedOn: Wm.Domain.Common.WmZone.LocalDate(head.CompletedAt ?? DateTimeOffset.UtcNow),  // V2-12: Berliner Tag
                Items: items.Select(i => i.ToContent()).ToList(),
                Defects: defects.Select(d => new ProtocolHtmlDocument.DefectView(
                    d.Description, d.Severity, d.RepairRecommended,
                    PhotosOf(d, photosByItem))).ToList(),
                Signature: head.CustomerAbsent ? null : ParseDataUri(head.SignatureDataUrl),
                SignerName: head.SignerName,
                CustomerAbsent: head.CustomerAbsent,
                ContentHash: head.ContentHash ?? "");

            var html = ProtocolHtmlDocument.Render(model);
            var pdf = await renderer.RenderAsync(html, ct);

            // Cachen (OrganizationId setzt der SaveChanges-Interceptor).
            ctx.ProtocolPdfs.Add(new ProtocolPdf
            {
                ProtocolId = protocolId, PdfBytes = pdf, ContentHash = head.ContentHash ?? "",
            });
            await ctx.SaveChangesAsync(ct);
            return pdf;
        }, ct);

    private static string? JoinAddress(string? street, string? plz, string? city)
    {
        var cityLine = string.Join(" ", new[] { plz, city }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var parts = new[] { street, cityLine }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        return parts.Length == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>025: alle Bilder eines Mangels für den Renderer — binär, über den
    /// geteilten Prüfpunkt (protocol_item_id). Keine Fotos ⇒ leere Liste.</summary>
    private static IReadOnlyList<ProtocolHtmlDocument.ImageRef> PhotosOf(
        Defect d, IReadOnlyDictionary<Guid, List<ProtocolPhoto>> byItem)
        => d.ProtocolItemId is { } iid && byItem.TryGetValue(iid, out var list)
            ? list.Select(p => new ProtocolHtmlDocument.ImageRef(p.ContentType, p.Bytes)).ToList()
            : [];

    /// <summary>Zerlegt eine Data-URL („data:image/png;base64,…") in den ImageRef,
    /// den der Renderer erwartet. Fremdformate/Unparsbares ⇒ null (PDF ohne Bild
    /// statt Render-Abbruch — das eingefrorene Protokoll bleibt abrufbar).</summary>
    private static ProtocolHtmlDocument.ImageRef? ParseDataUri(string? dataUri)
    {
        if (string.IsNullOrEmpty(dataUri) || !dataUri.StartsWith("data:", StringComparison.Ordinal))
            return null;
        var comma = dataUri.IndexOf(',');
        if (comma < 0) return null;
        var header = dataUri[5..comma];            // z. B. "image/png;base64"
        if (!header.Contains("base64", StringComparison.OrdinalIgnoreCase)) return null;
        var mime = header.Split(';', 2)[0];
        try
        {
            return new ProtocolHtmlDocument.ImageRef(mime, Convert.FromBase64String(dataUri[(comma + 1)..]));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
