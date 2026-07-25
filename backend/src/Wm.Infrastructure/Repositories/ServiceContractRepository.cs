using Microsoft.EntityFrameworkCore;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Repositories;

/// <summary>Listenzeile (Vertrags-Übersicht).</summary>
public sealed record ContractListRow(
    Guid Id, int? Number, string CustomerName, string Status, string Title,
    int PriceCents, string BillingInterval, DateOnly? StartOn, DateOnly? EndOn,
    DateOnly? NextInvoiceOn, DateTimeOffset CreatedAt);

/// <summary>Vollständiger Wartungsvertrag (Kopf).</summary>
public sealed record ContractDetail(
    Guid Id, int? Number, Guid CustomerId, string CustomerName, string Status,
    string Title, string? Notes, int TermMonths, DateOnly? StartOn, DateOnly? EndOn,
    int PriceCents, string BillingInterval, int TaxRatePercent, bool SmallBusiness,
    bool AutoRenew, int? RenewTermMonths, int NoticePeriodDays,
    DateOnly? NextInvoiceOn, DateOnly? LastInvoicedOn, DateOnly? CancelledOn, string? CancelNote,
    DateTimeOffset CreatedAt);

/// <summary>Eingabe zum Anlegen/Bearbeiten eines Vertrags (Entwurf).</summary>
public sealed record ContractInput(
    Guid? CustomerId, string Title, string? Notes, int TermMonths, int PriceCents,
    BillingInterval BillingInterval, bool AutoRenew, int? RenewTermMonths, int NoticePeriodDays);

public enum CreateContractError { None, NoCustomer }
public enum ActivateContractResult { Ok, NotFound, Forbidden }
public enum CancelContractResult { Ok, NotFound, Forbidden }

/// <summary>
/// Wartungsverträge (ADR-0076) — Verwaltung + Lebenszyklus. Anlegen (Entwurf), Liste, Detail, Entwurf
/// bearbeiten, <b>Aktivieren</b> (fortlaufende Nummer + Start/Ende + erste Abrechnung) und
/// <b>Kündigen/Verwerfen</b>. Nummernkreis + MwSt-Schnappschuss von der Org; Laufzeit/Termine über
/// <see cref="ContractMath"/>. Geld in Cent. Alles im Tenant-Scope (RLS).
/// </summary>
public sealed class ServiceContractRepository(WmDbContext ctx, ITenantContext tenant)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public Task<(CreateContractError Error, Guid? Id)> CreateAsync(ContractInput input, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            if (input.CustomerId is not { } cid ||
                !await ctx.Customers.AsNoTracking().AnyAsync(c => c.Id == cid && c.DeletedAt == null, ct))
                return (CreateContractError.NoCustomer, (Guid?)null);

            var org = await ctx.Organizations.AsNoTracking().SingleAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
            var contract = new ServiceContract
            {
                Id = Guid.NewGuid(), CustomerId = cid, Status = ContractStatus.Draft,
                Title = input.Title.Trim(), Notes = Clean(input.Notes),
                TermMonths = input.TermMonths, PriceCents = input.PriceCents,
                BillingInterval = input.BillingInterval,
                TaxRatePercent = org.QuoteTaxRatePercent, SmallBusiness = org.SmallBusiness,
                AutoRenew = input.AutoRenew, RenewTermMonths = input.RenewTermMonths,
                NoticePeriodDays = input.NoticePeriodDays,
            };
            ctx.ServiceContracts.Add(contract);
            await ctx.SaveChangesAsync(ct);
            return (CreateContractError.None, (Guid?)contract.Id);
        }, ct);

    public Task<IReadOnlyList<ContractListRow>> ListAsync(int skip, int take, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<ContractListRow>>(async () =>
        {
            var rows = await ctx.ServiceContracts.AsNoTracking()
                .OrderByDescending(c => c.CreatedAt).Skip(skip).Take(take)
                .Select(c => new
                {
                    c.Id, c.Number, c.CustomerId, c.Status, c.Title, c.PriceCents, c.BillingInterval,
                    c.StartOn, c.EndOn, c.NextInvoiceOn, c.CreatedAt,
                }).ToListAsync(ct);
            var names = await CustomerNames(rows.Select(r => r.CustomerId), ct);
            return rows.Select(r => new ContractListRow(
                r.Id, r.Number, names.GetValueOrDefault(r.CustomerId, "—"), Wire(r.Status), r.Title,
                r.PriceCents, WireInterval(r.BillingInterval), r.StartOn, r.EndOn, r.NextInvoiceOn, r.CreatedAt)).ToList();
        }, ct);

    public Task<int> CountAsync(CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.ServiceContracts.AsNoTracking().CountAsync(ct));

    public Task<ContractDetail?> GetAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return null;
            var name = (await CustomerNames([c.CustomerId], ct)).GetValueOrDefault(c.CustomerId, "—");
            return new ContractDetail(
                c.Id, c.Number, c.CustomerId, name, Wire(c.Status), c.Title, c.Notes, c.TermMonths,
                c.StartOn, c.EndOn, c.PriceCents, WireInterval(c.BillingInterval), c.TaxRatePercent, c.SmallBusiness,
                c.AutoRenew, c.RenewTermMonths, c.NoticePeriodDays, c.NextInvoiceOn, c.LastInvoicedOn,
                c.CancelledOn, c.CancelNote, c.CreatedAt);
        }, ct);

    /// <summary>Entwurf bearbeiten (nur im Status Entwurf). null ⇒ unbekannt; false ⇒ nicht mehr Entwurf.</summary>
    public Task<bool?> UpdateDraftAsync(Guid id, ContractInput input, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return (bool?)null;
            if (c.Status != ContractStatus.Draft) return false;
            c.Title = input.Title.Trim();
            c.Notes = Clean(input.Notes);
            c.TermMonths = input.TermMonths;
            c.PriceCents = input.PriceCents;
            c.BillingInterval = input.BillingInterval;
            c.AutoRenew = input.AutoRenew;
            c.RenewTermMonths = input.RenewTermMonths;
            c.NoticePeriodDays = input.NoticePeriodDays;
            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);

    /// <summary>Vertrag aktivieren: fortlaufende Nummer, Start/Ende (Start + Laufzeit) und erste
    /// Abrechnung (= Start). Nur aus dem Entwurf.</summary>
    public Task<ActivateContractResult> ActivateAsync(Guid id, DateOnly? startOn, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ActivateContractResult.NotFound;
            if (!ContractStateMachine.CanTransition(c.Status, ContractStatus.Active))
                return ActivateContractResult.Forbidden;

            var start = startOn ?? Today;
            var org = await ctx.Organizations.SingleAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
            c.Number = org.NextContractNumber;
            org.NextContractNumber++;
            c.StartOn = start;
            c.EndOn = ContractMath.EndOn(start, c.TermMonths);
            c.NextInvoiceOn = start;   // erste Abrechnung sofort fällig (Abrechnungs-Job erstellt sie)
            c.Status = ContractStatus.Active;
            await ctx.SaveChangesAsync(ct);
            return ActivateContractResult.Ok;
        }, ct);

    /// <summary>Vertrag kündigen (aktiv) bzw. verwerfen (Entwurf). Setzt Status Gekündigt + Datum/Notiz;
    /// keine weitere automatische Abrechnung.</summary>
    public Task<CancelContractResult> CancelAsync(Guid id, string? note, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return CancelContractResult.NotFound;
            if (!ContractStateMachine.CanTransition(c.Status, ContractStatus.Cancelled))
                return CancelContractResult.Forbidden;
            c.Status = ContractStatus.Cancelled;
            c.CancelledOn = Today;
            c.CancelNote = Clean(note);
            c.NextInvoiceOn = null;   // keine weitere Abrechnung
            await ctx.SaveChangesAsync(ct);
            return CancelContractResult.Ok;
        }, ct);

    private async Task<Dictionary<Guid, string>> CustomerNames(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await ctx.Customers.AsNoTracking()
            .Where(c => list.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.DisplayName, ct);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string Wire(ContractStatus s) => s switch
    {
        ContractStatus.Draft => "draft", ContractStatus.Active => "active",
        ContractStatus.Cancelled => "cancelled", ContractStatus.Expired => "expired", _ => "draft",
    };

    private static string WireInterval(BillingInterval i) => i switch
    {
        BillingInterval.Monthly => "monthly", BillingInterval.Quarterly => "quarterly",
        BillingInterval.Yearly => "yearly", _ => "yearly",
    };
}
