using Microsoft.EntityFrameworkCore;
using Wm.Domain.Documents;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Pdf;

/// <summary>Vertrag nicht gefunden (oder fremde Org — RLS) ⇒ Endpoint 404.</summary>
public sealed class ContractNotFoundException(Guid id) : Exception($"Wartungsvertrag {id} nicht gefunden.");

/// <summary>
/// ADR-0076 (P5) — rendert einen Wartungsvertrag als PDF: Model aus der DB bauen (Vertrag + Kunde +
/// Org-Absenderangaben), <see cref="ContractHtmlDocument.Render"/> (Domäne), Chromium-Rendering über
/// den geteilten <see cref="IProtocolPdfRenderer"/>. Ohne Cache (Vertrag veränderlich) — jeder Abruf
/// rendert frisch. Alles im Tenant-Scope (RLS).
/// </summary>
public sealed class ContractPdfService(WmDbContext ctx, IProtocolPdfRenderer renderer)
{
    public Task<byte[]> RenderAsync(Guid contractId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var head = await (
                from c in ctx.ServiceContracts.AsNoTracking()
                join cust in ctx.Customers.AsNoTracking() on c.CustomerId equals cust.Id
                join o in ctx.Organizations.AsNoTracking() on c.OrganizationId equals o.Id
                where c.Id == contractId
                select new
                {
                    c.Number, c.Status, c.Title, c.Notes, c.CreatedAt, c.TermMonths, c.StartOn, c.EndOn,
                    c.PriceCents, c.DiscountPercent, c.PriceIndexPercent, c.BillingInterval, c.TaxRatePercent, c.SmallBusiness, c.AutoRenew,
                    c.RenewTermMonths, c.NoticePeriodDays, c.NextInvoiceOn,
                    OrgName = o.Name, CustomerName = cust.DisplayName,
                    cust.Street, cust.PostalCode, cust.City,
                    o.CompanyStreet, o.CompanyPostalCode, o.CompanyCity, o.CompanyPhone, o.CompanyEmail,
                    o.VatId, o.TaxNumber,
                }).SingleOrDefaultAsync(ct);

            if (head is null) throw new ContractNotFoundException(contractId);

            var model = new ContractHtmlDocument.Model(
                OrgName: head.OrgName, Number: head.Number,
                IsDraft: head.Status == ContractStatus.Draft, StatusLabel: StatusLabel(head.Status),
                CreatedOn: Wm.Domain.Common.WmZone.LocalDate(head.CreatedAt),  // V2-12: Berliner Tag
                CustomerName: head.CustomerName, CustomerAddress: JoinAddress(head.Street, head.PostalCode, head.City),
                Title: head.Title, Notes: head.Notes,
                TermMonths: head.TermMonths, StartOn: head.StartOn, EndOn: head.EndOn,
                PriceCents: head.PriceCents, DiscountPercent: head.DiscountPercent,
                IntervalLabel: IntervalLabel(head.BillingInterval),
                TaxRatePercent: head.TaxRatePercent, SmallBusiness: head.SmallBusiness,
                AutoRenew: head.AutoRenew, RenewTermMonths: head.RenewTermMonths,
                NoticePeriodDays: head.NoticePeriodDays, NextInvoiceOn: head.NextInvoiceOn,
                Sender: new ContractHtmlDocument.Sender(
                    head.CompanyStreet, head.CompanyPostalCode, head.CompanyCity,
                    head.CompanyPhone, head.CompanyEmail, head.VatId, head.TaxNumber));

            return await renderer.RenderAsync(ContractHtmlDocument.Render(model), ct);
        }, ct);

    private static string StatusLabel(ContractStatus s) => s switch
    {
        ContractStatus.Draft => "Entwurf", ContractStatus.Active => "Aktiv",
        ContractStatus.Cancelled => "Gekündigt", ContractStatus.Expired => "Ausgelaufen", _ => "—",
    };

    private static string IntervalLabel(BillingInterval i) => i switch
    {
        BillingInterval.Monthly => "monatlich", BillingInterval.Quarterly => "quartalsweise",
        BillingInterval.Yearly => "jährlich", _ => "jährlich",
    };

    private static string? JoinAddress(string? street, string? plz, string? city)
    {
        var cityLine = string.Join(" ", new[] { plz, city }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var parts = new[] { street, cityLine }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        return parts.Length == 0 ? null : string.Join(", ", parts);
    }
}
