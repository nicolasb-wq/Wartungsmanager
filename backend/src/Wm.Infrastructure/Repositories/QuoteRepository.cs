using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Repositories;

/// <summary>Eine Position in der Angebotssicht (mit gerechneter Zeilensumme in Cent).</summary>
public sealed record QuoteLineView(
    Guid Id, int Position, string Description, decimal Quantity, int UnitPriceCents, long LineCents,
    Guid? SourceDefectId);

/// <summary>Vollständiges Angebot (Kopf + Positionen + gerechnete Summen).</summary>
public sealed record QuoteDetail(
    Guid Id, int Number, Guid CustomerId, string CustomerName, string? CustomerEmail, string Status,
    int TaxRatePercent, bool SmallBusiness, string? Title, string? Notes, DateTimeOffset CreatedAt,
    IReadOnlyList<QuoteLineView> Lines, long SubtotalCents, long TaxCents, long GrossCents);

/// <summary>Listenzeile (Übersicht).</summary>
public sealed record QuoteListRow(
    Guid Id, int Number, string CustomerName, string Status, long GrossCents, DateTimeOffset CreatedAt);

/// <summary>Eingabe-Position (Entwurf bearbeiten).</summary>
public sealed record QuoteLineInput(string Description, decimal Quantity, int UnitPriceCents);

public enum CreateQuoteError { None, NoCustomer, DefectsNotFound, DefectsNotOpen, MixedCustomers }

/// <summary>
/// D1 (ADR-0060) — Angebote. Erstellen (leer für einen Kunden ODER aus offenen Mängeln,
/// die dabei auf „angeboten" gehen), Liste, Detail, Entwurf bearbeiten, Statuswechsel.
/// Alles im Tenant-Scope (RLS); Geld in Cent, Summen zentral über <see cref="QuoteMath"/>.
/// </summary>
public sealed class QuoteRepository(WmDbContext ctx, ITenantContext tenant)
{
    /// <summary>Erstellt ein Angebot. Aus Mängeln: Kunde wird abgeleitet, die Mängel gehen
    /// auf „angeboten" und werden je eine Position. Sonst leeres Angebot für customerId.
    /// Gibt (Fehler, Angebots-Id) zurück — bei Fehler ist die Id null.</summary>
    public Task<(CreateQuoteError Error, Guid? Id)> CreateAsync(
        Guid? customerId, IReadOnlyList<Guid> defectIds, string? title, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            Guid custId;
            var defectRows = new List<(Guid Id, string Description)>();

            if (defectIds.Count > 0)
            {
                var rows = await (
                    from d in ctx.Defects.AsNoTracking()
                    join p in ctx.Protocols.AsNoTracking() on d.ProtocolId equals p.Id
                    join t in ctx.MaintenanceTasks.AsNoTracking() on p.TaskId equals t.Id
                    join pl in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals pl.Id
                    join a in ctx.Assets.AsNoTracking() on pl.AssetId equals a.Id
                    join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                    where defectIds.Contains(d.Id)
                    select new { d.Id, d.Description, d.Status, pr.CustomerId }).ToListAsync(ct);

                if (rows.Count != defectIds.Distinct().Count())
                    return (CreateQuoteError.DefectsNotFound, (Guid?)null);
                if (rows.Any(r => r.Status != DefectStatus.Open))
                    return (CreateQuoteError.DefectsNotOpen, (Guid?)null);
                var custs = rows.Select(r => r.CustomerId).Distinct().ToList();
                if (custs.Count != 1)
                    return (CreateQuoteError.MixedCustomers, (Guid?)null);
                custId = custs[0];
                defectRows = rows.Select(r => (r.Id, r.Description)).ToList();
            }
            else
            {
                if (customerId is null ||
                    !await ctx.Customers.AsNoTracking().AnyAsync(c => c.Id == customerId && c.DeletedAt == null, ct))
                    return (CreateQuoteError.NoCustomer, (Guid?)null);
                custId = customerId.Value;
            }

            // MwSt-Schnappschuss aus der Org (nur lesend ⇒ AsNoTracking); die fortlaufende Angebotsnummer
            // wird atomar vergeben (Review-Fix F3) — kein Read-modify-write-Race auf next_quote_number.
            var org = await ctx.Organizations.AsNoTracking().SingleAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
            var quote = new Quote
            {
                Id = Guid.NewGuid(), CustomerId = custId,
                Number = await OrgCounters.NextQuoteNumberAsync(ctx, tenant.RequiredOrganizationId, ct),
                Status = QuoteStatus.Draft, TaxRatePercent = org.QuoteTaxRatePercent,
                SmallBusiness = org.SmallBusiness, Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim(),
            };

            var pos = 1;
            foreach (var d in defectRows)
                quote.Lines.Add(new QuoteLine
                {
                    Id = Guid.NewGuid(), Position = pos++, Description = d.Description,
                    Quantity = 1m, UnitPriceCents = 0, SourceDefectId = d.Id,
                });
            ctx.Quotes.Add(quote);

            if (defectIds.Count > 0)
            {
                var defects = await ctx.Defects.Where(d => defectIds.Contains(d.Id)).ToListAsync(ct);
                foreach (var d in defects) { DefectStateMachine.EnsureTransition(d.Status, DefectStatus.Quoted); d.Status = DefectStatus.Quoted; }
            }

            await ctx.SaveChangesAsync(ct);
            return (CreateQuoteError.None, (Guid?)quote.Id);
        }, ct);

    public Task<IReadOnlyList<QuoteListRow>> ListAsync(int skip, int take, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<QuoteListRow>>(async () =>
        {
            var quotes = await ctx.Quotes.AsNoTracking()
                .OrderByDescending(q => q.CreatedAt)
                .Skip(skip).Take(take)
                .Select(q => new
                {
                    q.Id, q.Number, q.Status, q.TaxRatePercent, q.SmallBusiness, q.CustomerId, q.CreatedAt,
                    Lines = q.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                }).ToListAsync(ct);

            var names = await CustomerNames(quotes.Select(q => q.CustomerId), ct);
            return quotes.Select(q =>
            {
                var sub = QuoteMath.SubtotalCents(q.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
                return new QuoteListRow(q.Id, q.Number, names.GetValueOrDefault(q.CustomerId, "—"),
                    Wire(q.Status), QuoteMath.GrossCents(sub, q.TaxRatePercent, q.SmallBusiness), q.CreatedAt);
            }).ToList();
        }, ct);

    public Task<int> CountAsync(CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.Quotes.AsNoTracking().CountAsync(ct));

    public Task<QuoteDetail?> GetAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var q = await ctx.Quotes.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => new
                {
                    x.Id, x.Number, x.CustomerId, x.Status, x.TaxRatePercent, x.SmallBusiness,
                    x.Title, x.Notes, x.CreatedAt,
                    Lines = x.Lines.OrderBy(l => l.Position).Select(l => new
                    {
                        l.Id, l.Position, l.Description, l.Quantity, l.UnitPriceCents, l.SourceDefectId,
                    }).ToList(),
                }).SingleOrDefaultAsync(ct);
            if (q is null) return null;

            var name = (await CustomerNames([q.CustomerId], ct)).GetValueOrDefault(q.CustomerId, "—");
            // A2: Kunden-E-Mail fürs Vorbelegen des Empfängers beim Mailversand.
            var email = await ctx.Customers.AsNoTracking()
                .Where(c => c.Id == q.CustomerId).Select(c => c.Email).SingleOrDefaultAsync(ct);
            var lines = q.Lines.Select(l => new QuoteLineView(
                l.Id, l.Position, l.Description, l.Quantity, l.UnitPriceCents,
                QuoteMath.LineCents(l.Quantity, l.UnitPriceCents), l.SourceDefectId)).ToList();
            var sub = QuoteMath.SubtotalCents(q.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
            return new QuoteDetail(q.Id, q.Number, q.CustomerId, name, email, Wire(q.Status),
                q.TaxRatePercent, q.SmallBusiness, q.Title, q.Notes, q.CreatedAt, lines,
                sub, QuoteMath.TaxCents(sub, q.TaxRatePercent, q.SmallBusiness),
                QuoteMath.GrossCents(sub, q.TaxRatePercent, q.SmallBusiness));
        }, ct);

    /// <summary>Entwurf bearbeiten: Betreff/Notiz + Positionen ersetzen. Nur im Status
    /// „Entwurf" (sonst false ⇒ 409). Unbekannte Id ⇒ null.</summary>
    public Task<bool?> UpdateDraftAsync(
        Guid id, string? title, string? notes, IReadOnlyList<QuoteLineInput> lines, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var q = await ctx.Quotes.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (q is null) return (bool?)null;
            if (q.Status != QuoteStatus.Draft) return false;

            q.Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
            q.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            // Alte Positionen sauber per Bulk-Delete entfernen (kein Change-Tracker-Konflikt),
            // dann die neuen mit expliziter QuoteId anlegen (org_id setzt der Interceptor).
            await ctx.QuoteLines.Where(l => l.QuoteId == id).ExecuteDeleteAsync(ct);
            var pos = 1;
            foreach (var l in lines)
                ctx.QuoteLines.Add(new QuoteLine
                {
                    Id = Guid.NewGuid(), QuoteId = id, Position = pos++, Description = l.Description.Trim(),
                    Quantity = l.Quantity, UnitPriceCents = l.UnitPriceCents,
                });
            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);

    /// <summary>Statuswechsel (validiert). null ⇒ unbekannt; false ⇒ unerlaubter Übergang.</summary>
    public Task<bool?> SetStatusAsync(Guid id, QuoteStatus to, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var q = await ctx.Quotes.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (q is null) return (bool?)null;
            if (!QuoteStateMachine.CanTransition(q.Status, to) && q.Status != to) return false;
            q.Status = to;
            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);

    private async Task<Dictionary<Guid, string>> CustomerNames(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await ctx.Customers.AsNoTracking()
            .Where(c => list.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.DisplayName, ct);
    }

    private static string Wire(QuoteStatus s) => s switch
    {
        QuoteStatus.Draft => "draft", QuoteStatus.Sent => "sent",
        QuoteStatus.Accepted => "accepted", QuoteStatus.Rejected => "rejected", _ => "draft",
    };
}
