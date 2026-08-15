using Wm.Infrastructure.Common;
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
    int PriceCents, int DiscountPercent, int EffectivePriceCents, int PriceIndexPercent,
    string BillingInterval, int TaxRatePercent, bool SmallBusiness,
    bool AutoRenew, int? RenewTermMonths, int NoticePeriodDays,
    DateOnly? NextInvoiceOn, DateOnly? LastInvoicedOn, DateOnly? CancelledOn, string? CancelNote,
    DateTimeOffset CreatedAt);

/// <summary>Eingabe zum Anlegen/Bearbeiten eines Vertrags (Entwurf).</summary>
public sealed record ContractInput(
    Guid? CustomerId, string Title, string? Notes, int TermMonths, int PriceCents, int DiscountPercent,
    int PriceIndexPercent, BillingInterval BillingInterval, bool AutoRenew, int? RenewTermMonths, int NoticePeriodDays);

/// <summary>Ein Vertrag, der bald ausläuft (aktiv, Ende innerhalb des Fensters). <see cref="AutoRenew"/>
/// unterscheidet „verlängert sich automatisch" von „läuft aus".</summary>
public sealed record ExpiringContractRow(
    Guid Id, int? Number, string CustomerName, string Title,
    DateOnly EndOn, bool AutoRenew, int NoticePeriodDays);

/// <summary>Wiederkehrender Umsatz (ADR-0076 P6): MRR/ARR (netto) über alle aktiven Verträge plus die
/// bald auslaufenden Verträge. MRR/ARR sind Momentanwerte, kein Jahresbezug.</summary>
public sealed record ContractRevenueSummary(
    int ActiveCount, long MrrCents, long ArrCents, IReadOnlyList<ExpiringContractRow> Expiring);

/// <summary>Eine Anlage des Vertragskunden mit Abdeckungs-Info (P7). <see cref="InContract"/> = in DIESEM
/// Vertrag; <see cref="HasActivePlan"/> = es existiert ein aktiver Wartungsplan; <see cref="DefaultIntervalMonths"/>
/// = Wartungsintervall der Kategorie (für die automatische Plan-Erzeugung).</summary>
public sealed record ContractAssetRow(
    Guid AssetId, string Label, string PropertyLabel, bool InContract, bool HasActivePlan, int DefaultIntervalMonths);

public enum SetAssetsResult { Ok, NotFound, AlienAsset }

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
    private static DateOnly Today => WmTime.Today();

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
                DiscountPercent = input.DiscountPercent, PriceIndexPercent = input.PriceIndexPercent,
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

    /// <summary>Wiederkehrender Umsatz (P6): MRR/ARR (netto) aus allen aktiven Verträgen und die
    /// aktiven Verträge, deren Ende innerhalb von <paramref name="windowDays"/> Tagen liegt.</summary>
    public Task<ContractRevenueSummary> RevenueSummaryAsync(int windowDays = 90, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Prüfbefund P-12: zusätzlich zum Status auch das Laufzeitende prüfen. Der Status allein
            // genügt nicht — ein Vertrag, der nie abgerechnet wurde (z. B. Job stand still), bleibt
            // sonst „aktiv" und zählt über sein Ende hinaus in MRR/ARR mit.
            var heute = Today;
            var active = await ctx.ServiceContracts.AsNoTracking()
                .Where(c => c.Status == ContractStatus.Active
                            && (c.EndOn == null || c.EndOn >= heute))
                .Select(c => new
                {
                    c.Id, c.Number, c.CustomerId, c.Title, c.PriceCents, c.DiscountPercent, c.BillingInterval,
                    c.EndOn, c.AutoRenew, c.NoticePeriodDays,
                }).ToListAsync(ct);

            // MRR/ARR auf den EFFEKTIVEN Preis (nach Rabatt, P8).
            long arr = active.Sum(c => ContractMath.AnnualizedCents(
                ContractMath.EffectivePriceCents(c.PriceCents, c.DiscountPercent), c.BillingInterval));
            var mrr = ContractMath.MonthlyFromAnnual(arr);

            var limit = Today.AddDays(windowDays);
            var expiringSrc = active
                .Where(c => c.EndOn is { } e && e <= limit)
                .OrderBy(c => c.EndOn)
                .ToList();
            var names = await CustomerNames(expiringSrc.Select(c => c.CustomerId), ct);
            var expiring = expiringSrc.Select(c => new ExpiringContractRow(
                c.Id, c.Number, names.GetValueOrDefault(c.CustomerId, "—"), c.Title,
                c.EndOn!.Value, c.AutoRenew, c.NoticePeriodDays)).ToList();

            return new ContractRevenueSummary(active.Count, mrr, arr, expiring);
        }, ct);

    /// <summary>Anlagen-Abdeckung (P7): alle Anlagen des Vertragskunden mit der Info, ob sie in DIESEM
    /// Vertrag stehen und ob ein aktiver Wartungsplan existiert. null ⇒ Vertrag unbekannt.</summary>
    public Task<IReadOnlyList<ContractAssetRow>?> AssetCoverageAsync(Guid contractId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == contractId, ct);
            if (c is null) return (IReadOnlyList<ContractAssetRow>?)null;

            var inContract = await ctx.ServiceContractAssets.AsNoTracking()
                .Where(l => l.ServiceContractId == contractId).Select(l => l.AssetId).ToListAsync(ct);
            var inSet = inContract.ToHashSet();
            var activePlanAssets = (await ctx.MaintenancePlans.AsNoTracking()
                .Where(p => p.IsActive).Select(p => p.AssetId).ToListAsync(ct)).ToHashSet();

            // Alle Anlagen des Kunden (über Objekt), aktive Kategorie-Intervalle mitziehen.
            var rows = await (
                from a in ctx.Assets.AsNoTracking()
                join p in ctx.Properties.AsNoTracking() on a.PropertyId equals p.Id
                where p.CustomerId == c.CustomerId && a.DeletedAt == null
                select new
                {
                    a.Id, a.Label, PropertyLabel = p.Label, a.AssetCategoryId,
                }).ToListAsync(ct);

            var catIntervals = await ctx.AssetCategories.AsNoTracking()
                .ToDictionaryAsync(x => x.Id, x => x.DefaultIntervalMonths, ct);

            return (IReadOnlyList<ContractAssetRow>?)rows
                .OrderBy(r => r.PropertyLabel).ThenBy(r => r.Label)
                .Select(r => new ContractAssetRow(
                    r.Id, r.Label, r.PropertyLabel, inSet.Contains(r.Id), activePlanAssets.Contains(r.Id),
                    r.AssetCategoryId is { } cid ? catIntervals.GetValueOrDefault(cid, 12) : 12))
                .ToList();
        }, ct);

    /// <summary>Erzeugt in EINER Transaktion (Review-Fix F10) für die übergebenen Anlagen einen aktiven
    /// Wartungsplan (falls fehlend) und generiert die fälligen Aufgaben. Idempotent. Da alle Repos denselben
    /// (scoped) DbContext teilen, laufen die inneren Operationen in dieser Transaktion mit — schlägt eine
    /// fehl, wird der ganze Vorgang zurückgerollt (kein Teilzustand). Gibt die Zahl neu erzeugter Pläne
    /// zurück.</summary>
    public Task<int> GeneratePlansAsync(
        IReadOnlyList<(Guid AssetId, int IntervalMonths)> assets, PlanRepository plans,
        Wm.Domain.Maintenance.Application.MaintenancePlanService planService, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            int created = 0;
            foreach (var (assetId, interval) in assets)
            {
                var plan = await plans.UpsertAsync(assetId, interval, null, null, ct);
                if (plan is null) continue;
                await planService.GenerateForPlanAsync(plan.Id, ct: ct);
                created++;
            }
            return created;
        }, ct);

    /// <summary>Setzt die abgedeckten Anlagen eines Vertrags (Ersetzen). Fremd-Anlagen (nicht vom
    /// Vertragskunden) werden abgelehnt. NotFound ⇒ Vertrag unbekannt.</summary>
    public Task<SetAssetsResult> SetAssetsAsync(Guid contractId, IReadOnlyList<Guid> assetIds, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.SingleOrDefaultAsync(x => x.Id == contractId, ct);
            if (c is null) return SetAssetsResult.NotFound;

            var wanted = assetIds.Distinct().ToList();
            if (wanted.Count > 0)
            {
                // Nur Anlagen des Vertragskunden zulassen (RLS + Kundenbindung).
                var valid = await (
                    from a in ctx.Assets
                    join p in ctx.Properties on a.PropertyId equals p.Id
                    where p.CustomerId == c.CustomerId && a.DeletedAt == null && wanted.Contains(a.Id)
                    select a.Id).ToListAsync(ct);
                if (valid.Count != wanted.Count) return SetAssetsResult.AlienAsset;
            }

            var existing = await ctx.ServiceContractAssets
                .Where(l => l.ServiceContractId == contractId).ToListAsync(ct);
            ctx.ServiceContractAssets.RemoveRange(existing);
            foreach (var aid in wanted)
                ctx.ServiceContractAssets.Add(new ServiceContractAsset
                {
                    Id = Guid.NewGuid(), ServiceContractId = contractId, AssetId = aid,
                });
            await ctx.SaveChangesAsync(ct);
            return SetAssetsResult.Ok;
        }, ct);

    public Task<ContractDetail?> GetAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return null;
            var name = (await CustomerNames([c.CustomerId], ct)).GetValueOrDefault(c.CustomerId, "—");
            return new ContractDetail(
                c.Id, c.Number, c.CustomerId, name, Wire(c.Status), c.Title, c.Notes, c.TermMonths,
                c.StartOn, c.EndOn, c.PriceCents, c.DiscountPercent,
                (int)ContractMath.EffectivePriceCents(c.PriceCents, c.DiscountPercent), c.PriceIndexPercent,
                WireInterval(c.BillingInterval), c.TaxRatePercent, c.SmallBusiness,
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
            c.DiscountPercent = input.DiscountPercent;
            c.PriceIndexPercent = input.PriceIndexPercent;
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
            // Fortlaufende Vertragsnummer atomar vergeben (Review-Fix F3) — kein Read-modify-write-Race.
            c.Number = await OrgCounters.NextContractNumberAsync(ctx, tenant.RequiredOrganizationId, ct);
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
