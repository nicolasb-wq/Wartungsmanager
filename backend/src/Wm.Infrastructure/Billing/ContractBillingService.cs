using Microsoft.EntityFrameworkCore;
using Wm.Domain.Identity;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Billing;

/// <summary>Ergebnis einer einzelnen Vertrags-Abrechnung.</summary>
public enum ContractBillingResult { Billed, Nothing, NotActive, NotFound }

/// <summary>Zusammenfassung eines Abrechnungslaufs (wie viele Verträge fällig waren + Rechnungen erzeugt).</summary>
public sealed record ContractBillingRunSummary(int Due, int Invoiced);

/// <summary>
/// Wartungsverträge (ADR-0076, P3) — erzeugt aus aktiven Verträgen die fälligen Rechnungen. Je fällige
/// Periode entsteht EINE gestellte Rechnung (fortlaufende Nummer, Fälligkeit) mit einer Position
/// „Wartungsvertrag … (Zeitraum)" zum Vertragspreis; danach rückt <see cref="ServiceContract.NextInvoiceOn"/>
/// ein Intervall weiter. Am Laufzeitende: bei Auto-Verlängerung wird das Ende verlängert und weiter
/// abgerechnet, sonst endet die automatische Abrechnung (kein weiterer Termin). Pro Aufruf wird je
/// Vertrag höchstens EINE Periode abgerechnet (der tägliche Job holt Rückstände über Tage auf) — so
/// entsteht nie unerwartet ein Stapel Rechnungen. Alles im Tenant-Scope (RLS), Geld in Cent.
/// </summary>
public sealed class ContractBillingService(WmDbContext ctx, ITenantContext tenant)
{
    /// <summary>Job-Lauf: alle aktiven Verträge, deren Abrechnung fällig ist (Termin ≤ heute), einmal abrechnen.</summary>
    public Task<ContractBillingRunSummary> RunDueAsync(DateOnly today, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var dueIds = await ctx.ServiceContracts.AsNoTracking()
                .Where(c => c.Status == ContractStatus.Active && c.NextInvoiceOn != null && c.NextInvoiceOn <= today)
                .OrderBy(c => c.NextInvoiceOn).Select(c => c.Id).ToListAsync(ct);

            var org = await ctx.Organizations.SingleAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
            int invoiced = 0;
            foreach (var id in dueIds)
            {
                var c = await ctx.ServiceContracts.SingleAsync(x => x.Id == id, ct);
                if (BillOne(c, org)) invoiced++;
            }
            await ctx.SaveChangesAsync(ct);
            return new ContractBillingRunSummary(dueIds.Count, invoiced);
        }, ct);

    /// <summary>„Jetzt abrechnen" (manuell): rechnet die anstehende Periode eines aktiven Vertrags sofort ab,
    /// unabhängig davon, ob der Termin schon erreicht ist. Nothing ⇒ nichts abzurechnen (kein Termin).</summary>
    public Task<ContractBillingResult> BillNowAsync(Guid contractId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.SingleOrDefaultAsync(x => x.Id == contractId, ct);
            if (c is null) return ContractBillingResult.NotFound;
            if (c.Status != ContractStatus.Active) return ContractBillingResult.NotActive;
            if (c.NextInvoiceOn is null) return ContractBillingResult.Nothing;

            var org = await ctx.Organizations.SingleAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
            BillOne(c, org);
            await ctx.SaveChangesAsync(ct);
            return ContractBillingResult.Billed;
        }, ct);

    /// <summary>Erzeugt eine gestellte Rechnung für die anstehende Periode und rückt den Vertrag weiter.
    /// Fügt die Rechnung dem Change-Tracker hinzu; der Aufrufer speichert. false ⇒ nichts fällig.</summary>
    private bool BillOne(ServiceContract c, Organization org)
    {
        if (c.NextInvoiceOn is not { } periodStart) return false;

        var periodEnd = ContractMath.NextBillingDate(periodStart, c.BillingInterval).AddDays(-1);
        var zeitraum = $"{periodStart:dd.MM.yyyy}–{periodEnd:dd.MM.yyyy}";

        var invoice = new Invoice
        {
            Id = Guid.NewGuid(), CustomerId = c.CustomerId,
            Status = InvoiceStatus.Issued, TaxRatePercent = c.TaxRatePercent, SmallBusiness = c.SmallBusiness,
            PaymentTermDays = org.DefaultPaymentTermDays,
            Title = $"Wartungsvertrag Nr. {c.Number} — {zeitraum}",
            Number = org.NextInvoiceNumber, IssuedOn = periodStart, DueOn = periodStart.AddDays(org.DefaultPaymentTermDays),
        };
        org.NextInvoiceNumber++;
        // Effektiver Preis nach Vertragsrabatt (P8); Rabatt transparent in der Positionsbeschreibung.
        var effective = (int)ContractMath.EffectivePriceCents(c.PriceCents, c.DiscountPercent);
        var rabattText = c.DiscountPercent > 0 ? $", abzgl. {c.DiscountPercent} % Rabatt" : "";
        invoice.Lines.Add(new InvoiceLine
        {
            Id = Guid.NewGuid(), InvoiceId = invoice.Id, Position = 1,
            Description = $"Wartungsvertrag {c.Title} ({zeitraum}{rabattText})", Quantity = 1m, UnitPriceCents = effective,
        });
        // OrganizationId setzt der SaveChanges-Interceptor automatisch (ITenantEntity) — im Org-Scope.
        ctx.Invoices.Add(invoice);

        // Vertrag weiterrücken.
        c.LastInvoicedOn = periodStart;
        var next = ContractMath.NextBillingDate(periodStart, c.BillingInterval);
        if (c.EndOn is { } end && next >= end)
        {
            // Laufzeitende erreicht: verlängern (weiter abrechnen) oder Abrechnung beenden.
            if (c.AutoRenew)
            {
                c.EndOn = ContractMath.RenewedEnd(end, c.TermMonths, c.RenewTermMonths);
                c.NextInvoiceOn = next;
                c.RenewalRemindedOn = null;   // neue Laufzeit ⇒ erneut an Ablauf/Kündigung erinnern (P9)
                if (c.PriceIndexPercent > 0)  // Preisgleitklausel: Preis der neuen Laufzeit anheben (P10)
                    c.PriceCents = ContractMath.IndexedPriceCents(c.PriceCents, c.PriceIndexPercent);
            }
            else
            {
                c.NextInvoiceOn = null;   // vollständig abgerechnet — kein weiterer Termin
            }
        }
        else
        {
            c.NextInvoiceOn = next;
        }
        return true;
    }
}
