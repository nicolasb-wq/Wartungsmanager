using Microsoft.EntityFrameworkCore;
using Wm.Domain.Documents;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Pdf;

/// <summary>Angebot nicht gefunden (oder fremde Org — RLS) ⇒ Endpoint 404.</summary>
public sealed class QuoteNotFoundException(Guid id)
    : Exception($"Angebot {id} nicht gefunden.");

/// <summary>
/// D1b — rendert ein Angebot als PDF: Model aus der DB bauen (Kopf + Kunde + Org +
/// Positionen), <see cref="QuoteHtmlDocument.Render"/> (Domäne), Chromium-Rendering
/// über den geteilten <see cref="IProtocolPdfRenderer"/>.
///
/// BEWUSST OHNE CACHE: anders als das eingefrorene Protokoll ist ein Angebot im
/// Entwurf veränderlich (und selbst nach „gesendet" ändern MwSt-/Kleinunternehmer-
/// Schnappschuss die Darstellung nie mehr, aber Positionen sind klein). Jeder Abruf
/// rendert frisch — nie stale, keine neue Tabelle/Migration nötig.
/// </summary>
public sealed class QuotePdfService(WmDbContext ctx, IProtocolPdfRenderer renderer)
{
    public Task<byte[]> RenderAsync(Guid quoteId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var head = await (
                from q in ctx.Quotes.AsNoTracking()
                join c in ctx.Customers.AsNoTracking() on q.CustomerId equals c.Id
                join o in ctx.Organizations.AsNoTracking() on q.OrganizationId equals o.Id
                where q.Id == quoteId
                select new
                {
                    q.Number, q.Status, q.TaxRatePercent, q.SmallBusiness, q.Title, q.Notes, q.CreatedAt,
                    OrgName = o.Name, CustomerName = c.DisplayName,
                    c.Street, c.PostalCode, c.City,
                    // D1c — Absenderangaben des Betriebs für den PDF-Kopf/-Fuß.
                    o.CompanyStreet, o.CompanyPostalCode, o.CompanyCity,
                    o.CompanyPhone, o.CompanyEmail, o.VatId, o.TaxNumber,
                }).SingleOrDefaultAsync(ct);

            if (head is null)
                throw new QuoteNotFoundException(quoteId);

            var lines = await ctx.QuoteLines.AsNoTracking()
                .Where(l => l.QuoteId == quoteId).OrderBy(l => l.Position)
                .Select(l => new QuoteHtmlDocument.LineView(l.Description, l.Quantity, l.UnitPriceCents))
                .ToListAsync(ct);

            var model = new QuoteHtmlDocument.Model(
                OrgName: head.OrgName,
                Number: head.Number,
                IsDraft: head.Status == Domain.Sales.QuoteStatus.Draft,
                CreatedOn: Wm.Domain.Common.WmZone.LocalDate(head.CreatedAt),  // V2-12: Berliner Tag
                CustomerName: head.CustomerName,
                CustomerAddress: JoinAddress(head.Street, head.PostalCode, head.City),
                Title: head.Title,
                Notes: head.Notes,
                TaxRatePercent: head.TaxRatePercent,
                SmallBusiness: head.SmallBusiness,
                Lines: lines,
                Sender: new QuoteHtmlDocument.Sender(
                    head.CompanyStreet, head.CompanyPostalCode, head.CompanyCity,
                    head.CompanyPhone, head.CompanyEmail, head.VatId, head.TaxNumber));

            var html = QuoteHtmlDocument.Render(model);
            return await renderer.RenderAsync(html, ct);
        }, ct);

    private static string? JoinAddress(string? street, string? plz, string? city)
    {
        var cityLine = string.Join(" ", new[] { plz, city }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var parts = new[] { street, cityLine }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        return parts.Length == 0 ? null : string.Join(", ", parts);
    }
}
