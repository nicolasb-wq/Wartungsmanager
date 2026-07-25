using Microsoft.EntityFrameworkCore;
using Wm.Domain.Inventory;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Repositories;

/// <summary>Eine Position in der Rechnungssicht (mit gerechneter Zeilensumme in Cent).</summary>
public sealed record InvoiceLineView(
    Guid Id, int Position, string Description, decimal Quantity, int UnitPriceCents, long LineCents,
    Guid? SourceMaterialId);

/// <summary>Vollständige Rechnung (Kopf + Positionen + Summen + Zahlungsdaten + Mahnstand).</summary>
public sealed record InvoiceDetail(
    Guid Id, int? Number, Guid CustomerId, string CustomerName, string? CustomerEmail, string Status,
    int TaxRatePercent, bool SmallBusiness, int PaymentTermDays, string? Title, string? Notes,
    Guid? SourceQuoteId, DateOnly? IssuedOn, DateOnly? DueOn, DateOnly? PaidOn, DateTimeOffset CreatedAt,
    IReadOnlyList<InvoiceLineView> Lines, long SubtotalCents, long TaxCents, long GrossCents,
    // Mahnwesen (ADR-0070): erreichte Stufe + Datum + fällige Gebühr; OrgReminderFeeCents = die am
    // Betrieb hinterlegte Gebühr je Stufe (damit das Büro die nächste Stufe vorab beziffern kann).
    int ReminderLevel, DateOnly? LastRemindedOn, int ReminderFeeCents, int OrgReminderFeeCents);

/// <summary>Listenzeile (Übersicht).</summary>
public sealed record InvoiceListRow(
    Guid Id, int? Number, string CustomerName, string Status,
    long GrossCents, DateOnly? IssuedOn, DateOnly? DueOn, DateOnly? PaidOn, DateTimeOffset CreatedAt);

/// <summary>Offene-Posten-Zeile: eine gestellte, noch nicht bezahlte Rechnung mit Mahnstand.
/// <see cref="OpenCents"/> = Rechnungsbetrag + aktuell fällige Mahngebühr (die tatsächliche Forderung).</summary>
public sealed record OpenInvoiceRow(
    Guid Id, int? Number, string CustomerName, long GrossCents, long ReminderFeeCents, long OpenCents,
    DateOnly? IssuedOn, DateOnly? DueOn, int ReminderLevel, DateOnly? LastRemindedOn);

/// <summary>Summe der Offenen Posten (Anzahl + offener Gesamtbetrag, davon überfällig).</summary>
public sealed record OpenItemsSummary(
    IReadOnlyList<OpenInvoiceRow> Items, int Count, long OpenTotalCents, int OverdueCount, long OverdueOpenCents);

/// <summary>Eingabe-Position (Entwurf bearbeiten). SourceMaterialId (optional) bucht beim
/// Stellen der Rechnung einen Lager-Abgang.</summary>
public sealed record InvoiceLineInput(string Description, decimal Quantity, int UnitPriceCents, Guid? SourceMaterialId);

public enum CreateInvoiceError { None, NoCustomer, QuoteNotFound, QuoteNotAccepted, QuoteAlreadyInvoiced }

/// <summary>
/// D2 (ADR-0063) — Rechnungen. Erstellen (aus einem angenommenen Angebot ODER frei für einen
/// Kunden), Liste, Detail, Entwurf bearbeiten, Statuswechsel. Die fortlaufende Nummer +
/// Rechnungsdatum + Fälligkeit entstehen ERST bei „gestellt". Geld in Cent, Summen über
/// <see cref="QuoteMath"/> (dieselbe Mathematik wie beim Angebot).
/// </summary>
public sealed class InvoiceRepository(WmDbContext ctx, ITenantContext tenant)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>Erstellt eine Rechnung (Status Entwurf, noch OHNE Nummer). Aus Angebot:
    /// Positionen/MwSt werden übernommen; sonst leer für customerId. Gibt (Fehler, Id) zurück.</summary>
    public Task<(CreateInvoiceError Error, Guid? Id)> CreateAsync(
        Guid? customerId, Guid? sourceQuoteId, string? title, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var org = await ctx.Organizations.SingleAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
            var invoice = new Invoice
            {
                Id = Guid.NewGuid(), Status = InvoiceStatus.Draft,
                PaymentTermDays = org.DefaultPaymentTermDays,
                Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim(),
            };

            if (sourceQuoteId is { } qid)
            {
                var quote = await ctx.Quotes.AsNoTracking()
                    .Where(q => q.Id == qid)
                    .Select(q => new { q.Id, q.CustomerId, q.Status, q.TaxRatePercent, q.SmallBusiness, q.Title })
                    .SingleOrDefaultAsync(ct);
                if (quote is null) return (CreateInvoiceError.QuoteNotFound, (Guid?)null);
                if (quote.Status != QuoteStatus.Accepted) return (CreateInvoiceError.QuoteNotAccepted, (Guid?)null);
                // Ein Angebot nur einmal abrechnen (stornierte Rechnungen zählen nicht).
                var already = await ctx.Invoices.AsNoTracking()
                    .AnyAsync(i => i.SourceQuoteId == qid && i.Status != InvoiceStatus.Cancelled, ct);
                if (already) return (CreateInvoiceError.QuoteAlreadyInvoiced, (Guid?)null);

                invoice.CustomerId = quote.CustomerId;
                invoice.SourceQuoteId = quote.Id;
                invoice.TaxRatePercent = quote.TaxRatePercent;   // Schnappschuss vom Angebot
                invoice.SmallBusiness = quote.SmallBusiness;
                invoice.Title ??= string.IsNullOrWhiteSpace(quote.Title) ? null : quote.Title;

                var lines = await ctx.QuoteLines.AsNoTracking()
                    .Where(l => l.QuoteId == qid).OrderBy(l => l.Position)
                    .Select(l => new { l.Position, l.Description, l.Quantity, l.UnitPriceCents })
                    .ToListAsync(ct);
                foreach (var l in lines)
                    invoice.Lines.Add(new InvoiceLine
                    {
                        Id = Guid.NewGuid(), Position = l.Position, Description = l.Description,
                        Quantity = l.Quantity, UnitPriceCents = l.UnitPriceCents,
                    });
            }
            else
            {
                if (customerId is null ||
                    !await ctx.Customers.AsNoTracking().AnyAsync(c => c.Id == customerId && c.DeletedAt == null, ct))
                    return (CreateInvoiceError.NoCustomer, (Guid?)null);
                invoice.CustomerId = customerId.Value;
                invoice.TaxRatePercent = org.QuoteTaxRatePercent;   // Schnappschuss der aktuellen Org-Vorgabe
                invoice.SmallBusiness = org.SmallBusiness;
            }

            ctx.Invoices.Add(invoice);
            await ctx.SaveChangesAsync(ct);
            return (CreateInvoiceError.None, (Guid?)invoice.Id);
        }, ct);

    public Task<IReadOnlyList<InvoiceListRow>> ListAsync(int skip, int take, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<InvoiceListRow>>(async () =>
        {
            var rows = await ctx.Invoices.AsNoTracking()
                .OrderByDescending(i => i.CreatedAt)
                .Skip(skip).Take(take)
                .Select(i => new
                {
                    i.Id, i.Number, i.Status, i.TaxRatePercent, i.SmallBusiness, i.CustomerId,
                    i.IssuedOn, i.DueOn, i.PaidOn, i.CreatedAt,
                    Lines = i.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                }).ToListAsync(ct);

            var names = await CustomerNames(rows.Select(r => r.CustomerId), ct);
            return rows.Select(r =>
            {
                var sub = QuoteMath.SubtotalCents(r.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
                return new InvoiceListRow(r.Id, r.Number, names.GetValueOrDefault(r.CustomerId, "—"),
                    Wire(r.Status), QuoteMath.GrossCents(sub, r.TaxRatePercent, r.SmallBusiness),
                    r.IssuedOn, r.DueOn, r.PaidOn, r.CreatedAt);
            }).ToList();
        }, ct);

    public Task<int> CountAsync(CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.Invoices.AsNoTracking().CountAsync(ct));

    /// <summary>Offene Posten: alle GESTELLTEN (noch nicht bezahlten/stornierten) Rechnungen, die
    /// älteste Fälligkeit zuerst (überfällige oben). Offener Betrag = Rechnungsbetrag + fällige
    /// Mahngebühr. „Überfällig" = Fälligkeit vor heute.</summary>
    public Task<OpenItemsSummary> OpenItemsAsync(CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var rows = await ctx.Invoices.AsNoTracking()
                .Where(i => i.Status == InvoiceStatus.Issued)
                .Select(i => new
                {
                    i.Id, i.Number, i.CustomerId, i.TaxRatePercent, i.SmallBusiness,
                    i.IssuedOn, i.DueOn, i.ReminderLevel, i.ReminderFeeCents, i.LastRemindedOn,
                    Lines = i.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                }).ToListAsync(ct);

            var names = await CustomerNames(rows.Select(r => r.CustomerId), ct);
            var items = rows.Select(r =>
            {
                var sub = QuoteMath.SubtotalCents(r.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
                var gross = QuoteMath.GrossCents(sub, r.TaxRatePercent, r.SmallBusiness);
                return new OpenInvoiceRow(
                    r.Id, r.Number, names.GetValueOrDefault(r.CustomerId, "—"),
                    gross, r.ReminderFeeCents, gross + r.ReminderFeeCents,
                    r.IssuedOn, r.DueOn, r.ReminderLevel, r.LastRemindedOn);
            })
            // Fälligkeit aufsteigend (früheste/überfälligste oben); ohne Fälligkeit ans Ende.
            .OrderBy(x => x.DueOn ?? DateOnly.MaxValue).ThenBy(x => x.Number ?? int.MaxValue)
            .ToList();

            var overdue = items.Where(x => x.DueOn is { } d && d < Today).ToList();
            return new OpenItemsSummary(
                items, items.Count, items.Sum(x => x.OpenCents),
                overdue.Count, overdue.Sum(x => x.OpenCents));
        }, ct);

    public Task<InvoiceDetail?> GetAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var i = await ctx.Invoices.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => new
                {
                    x.Id, x.Number, x.CustomerId, x.Status, x.TaxRatePercent, x.SmallBusiness,
                    x.PaymentTermDays, x.Title, x.Notes, x.SourceQuoteId,
                    x.IssuedOn, x.DueOn, x.PaidOn, x.CreatedAt,
                    x.ReminderLevel, x.LastRemindedOn, x.ReminderFeeCents,
                    Lines = x.Lines.OrderBy(l => l.Position).Select(l => new
                    {
                        l.Id, l.Position, l.Description, l.Quantity, l.UnitPriceCents, l.SourceMaterialId,
                    }).ToList(),
                }).SingleOrDefaultAsync(ct);
            if (i is null) return null;

            var name = (await CustomerNames([i.CustomerId], ct)).GetValueOrDefault(i.CustomerId, "—");
            // A2: Kunden-E-Mail fürs Vorbelegen des Empfängers beim Mailversand.
            var email = await ctx.Customers.AsNoTracking()
                .Where(c => c.Id == i.CustomerId).Select(c => c.Email).SingleOrDefaultAsync(ct);
            // Mahnwesen: Gebühr je Stufe des Betriebs (für die Vorschau der nächsten Mahnstufe).
            var orgFee = await ctx.Organizations.AsNoTracking()
                .Where(o => o.Id == tenant.RequiredOrganizationId)
                .Select(o => o.ReminderFeeCents).SingleAsync(ct);
            var lines = i.Lines.Select(l => new InvoiceLineView(
                l.Id, l.Position, l.Description, l.Quantity, l.UnitPriceCents,
                QuoteMath.LineCents(l.Quantity, l.UnitPriceCents), l.SourceMaterialId)).ToList();
            var sub = QuoteMath.SubtotalCents(i.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
            return new InvoiceDetail(i.Id, i.Number, i.CustomerId, name, email, Wire(i.Status),
                i.TaxRatePercent, i.SmallBusiness, i.PaymentTermDays, i.Title, i.Notes, i.SourceQuoteId,
                i.IssuedOn, i.DueOn, i.PaidOn, i.CreatedAt, lines,
                sub, QuoteMath.TaxCents(sub, i.TaxRatePercent, i.SmallBusiness),
                QuoteMath.GrossCents(sub, i.TaxRatePercent, i.SmallBusiness),
                i.ReminderLevel, i.LastRemindedOn, i.ReminderFeeCents, orgFee);
        }, ct);

    /// <summary>Entwurf bearbeiten: Betreff/Notiz + Positionen ersetzen. Nur im Status
    /// „Entwurf" (sonst false ⇒ 409). Unbekannte Id ⇒ null.</summary>
    public Task<bool?> UpdateDraftAsync(
        Guid id, string? title, string? notes, IReadOnlyList<InvoiceLineInput> lines, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var inv = await ctx.Invoices.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (inv is null) return (bool?)null;
            if (inv.Status != InvoiceStatus.Draft) return false;

            inv.Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
            inv.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            await ctx.InvoiceLines.Where(l => l.InvoiceId == id).ExecuteDeleteAsync(ct);
            var pos = 1;
            foreach (var l in lines)
                ctx.InvoiceLines.Add(new InvoiceLine
                {
                    Id = Guid.NewGuid(), InvoiceId = id, Position = pos++, Description = l.Description.Trim(),
                    Quantity = l.Quantity, UnitPriceCents = l.UnitPriceCents, SourceMaterialId = l.SourceMaterialId,
                });
            await ctx.SaveChangesAsync(ct);
            return true;
        }, ct);

    /// <summary>Statuswechsel (validiert). Beim Übergang Entwurf→Gestellt wird die fortlaufende
    /// Nummer vergeben und Rechnungsdatum/Fälligkeit gesetzt; Gestellt→Bezahlt setzt das
    /// Zahldatum. null ⇒ unbekannt; false ⇒ unerlaubter Übergang; „empty" ⇒ Rechnung ohne
    /// Positionen kann nicht gestellt werden (422).</summary>
    public Task<SetInvoiceStatusResult> SetStatusAsync(Guid id, InvoiceStatus to, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var inv = await ctx.Invoices.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (inv is null) return SetInvoiceStatusResult.NotFound;
            if (!InvoiceStateMachine.CanTransition(inv.Status, to) && inv.Status != to)
                return SetInvoiceStatusResult.Forbidden;

            if (inv.Status != to && to == InvoiceStatus.Issued)
            {
                var hasLines = await ctx.InvoiceLines.AnyAsync(l => l.InvoiceId == id, ct);
                if (!hasLines) return SetInvoiceStatusResult.Empty;

                var org = await ctx.Organizations.SingleAsync(o => o.Id == tenant.RequiredOrganizationId, ct);
                inv.Number = org.NextInvoiceNumber;
                org.NextInvoiceNumber++;
                inv.IssuedOn = Today;
                inv.DueOn = Today.AddDays(inv.PaymentTermDays);

                // D3b: Material-Positionen buchen jetzt einen Lager-Abgang (Material verbraucht).
                // Bewusst OHNE Negativ-Sperre — das Material wurde am Auftrag real verwendet;
                // ein Zählfehler wird per Korrektur bereinigt, die Rechnung bildet die Realität ab.
                var matLines = await ctx.InvoiceLines
                    .Where(l => l.InvoiceId == id && l.SourceMaterialId != null)
                    .Select(l => new { MaterialId = l.SourceMaterialId!.Value, l.Quantity })
                    .ToListAsync(ct);
                foreach (var group in matLines.GroupBy(l => l.MaterialId))
                {
                    var qty = group.Sum(x => x.Quantity);
                    var mat = await ctx.Materials.SingleOrDefaultAsync(m => m.Id == group.Key, ct);
                    if (mat is null) continue;
                    mat.Stock -= qty;
                    ctx.MaterialMovements.Add(new MaterialMovement
                    {
                        Id = Guid.NewGuid(), MaterialId = mat.Id, Delta = -qty,
                        Reason = MovementReason.Consumption, Note = $"Rechnung Nr. {inv.Number}",
                    });
                }
            }
            else if (inv.Status != to && to == InvoiceStatus.Paid)
            {
                inv.PaidOn = Today;
            }

            inv.Status = to;
            await ctx.SaveChangesAsync(ct);
            return SetInvoiceStatusResult.Ok;
        }, ct);

    private async Task<Dictionary<Guid, string>> CustomerNames(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await ctx.Customers.AsNoTracking()
            .Where(c => list.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.DisplayName, ct);
    }

    private static string Wire(InvoiceStatus s) => s switch
    {
        InvoiceStatus.Draft => "draft", InvoiceStatus.Issued => "issued",
        InvoiceStatus.Paid => "paid", InvoiceStatus.Cancelled => "cancelled", _ => "draft",
    };
}

public enum SetInvoiceStatusResult { Ok, NotFound, Forbidden, Empty }
