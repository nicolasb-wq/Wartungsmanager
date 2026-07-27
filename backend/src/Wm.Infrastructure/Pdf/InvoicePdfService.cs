using Microsoft.EntityFrameworkCore;
using Wm.Domain.Documents;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Pdf;

/// <summary>Rechnung nicht gefunden (oder fremde Org — RLS) ⇒ Endpoint 404.</summary>
public sealed class InvoiceNotFoundException(Guid id)
    : Exception($"Rechnung {id} nicht gefunden.");

/// <summary>
/// D2b — rendert eine Rechnung als PDF: Model aus der DB bauen (Kopf + Kunde + Org inkl.
/// Bankverbindung + Positionen), <see cref="InvoiceHtmlDocument.Render"/> (Domäne),
/// Chromium-Rendering über den geteilten <see cref="IProtocolPdfRenderer"/>. Bewusst
/// OHNE Cache (Entwurf veränderlich; auch Statuswechsel ändern die Darstellung) — jeder
/// Abruf rendert frisch, keine neue Tabelle nötig.
/// </summary>
public sealed class InvoicePdfService(WmDbContext ctx, IProtocolPdfRenderer renderer)
{
    public Task<byte[]> RenderAsync(Guid invoiceId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var head = await (
                from i in ctx.Invoices.AsNoTracking()
                join c in ctx.Customers.AsNoTracking() on i.CustomerId equals c.Id
                join o in ctx.Organizations.AsNoTracking() on i.OrganizationId equals o.Id
                where i.Id == invoiceId
                select new
                {
                    i.Number, i.Status, i.TaxRatePercent, i.SmallBusiness, i.Title, i.Notes,
                    i.CreatedAt, i.IssuedOn, i.DueOn, i.PaidOn,
                    OrgName = o.Name, CustomerName = c.DisplayName,
                    c.Street, c.PostalCode, c.City,
                    o.CompanyStreet, o.CompanyPostalCode, o.CompanyCity,
                    o.CompanyPhone, o.CompanyEmail, o.VatId, o.TaxNumber,
                    o.Iban, o.Bic, o.BankName,
                }).SingleOrDefaultAsync(ct);

            if (head is null)
                throw new InvoiceNotFoundException(invoiceId);

            var lines = await ctx.InvoiceLines.AsNoTracking()
                .Where(l => l.InvoiceId == invoiceId).OrderBy(l => l.Position)
                .Select(l => new InvoiceHtmlDocument.LineView(l.Description, l.Quantity, l.UnitPriceCents))
                .ToListAsync(ct);

            var model = new InvoiceHtmlDocument.Model(
                OrgName: head.OrgName,
                Number: head.Number,
                IsDraft: head.Status == InvoiceStatus.Draft,
                IsCancelled: head.Status == InvoiceStatus.Cancelled,
                IsPaid: head.Status == InvoiceStatus.Paid,
                CreatedOn: Wm.Domain.Common.WmZone.LocalDate(head.CreatedAt),  // V2-12: Berliner Tag
                IssuedOn: head.IssuedOn, DueOn: head.DueOn, PaidOn: head.PaidOn,
                CustomerName: head.CustomerName,
                CustomerAddress: JoinAddress(head.Street, head.PostalCode, head.City),
                Title: head.Title, Notes: head.Notes,
                TaxRatePercent: head.TaxRatePercent, SmallBusiness: head.SmallBusiness,
                Lines: lines,
                Sender: new InvoiceHtmlDocument.Sender(
                    head.CompanyStreet, head.CompanyPostalCode, head.CompanyCity,
                    head.CompanyPhone, head.CompanyEmail, head.VatId, head.TaxNumber),
                Bank: new InvoiceHtmlDocument.Bank(head.Iban, head.Bic, head.BankName));

            var html = InvoiceHtmlDocument.Render(model);
            return await renderer.RenderAsync(html, ct);
        }, ct);

    private static string? JoinAddress(string? street, string? plz, string? city)
    {
        var cityLine = string.Join(" ", new[] { plz, city }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var parts = new[] { street, cityLine }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        return parts.Length == 0 ? null : string.Join(", ", parts);
    }
}
