using Wm.Infrastructure.Common;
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

/// <summary>Eine Zahlung zur Rechnung (Zahlungseingang, auch Teilzahlung).</summary>
public sealed record InvoicePaymentView(Guid Id, int AmountCents, DateOnly PaidOn, string? Note);

/// <summary>Vollständige Rechnung (Kopf + Positionen + Summen + Zahlungsdaten + Mahnstand + Zahlungen).</summary>
public sealed record InvoiceDetail(
    Guid Id, int? Number, Guid CustomerId, string CustomerName, string? CustomerEmail, string Status,
    int TaxRatePercent, bool SmallBusiness, int PaymentTermDays, string? Title, string? Notes,
    Guid? SourceQuoteId, DateOnly? IssuedOn, DateOnly? DueOn, DateOnly? PaidOn, DateTimeOffset CreatedAt,
    IReadOnlyList<InvoiceLineView> Lines, long SubtotalCents, long TaxCents, long GrossCents,
    // Mahnwesen (ADR-0070): erreichte Stufe + Datum + fällige Gebühr; OrgReminderFeeCents = die am
    // Betrieb hinterlegte Gebühr je Stufe (damit das Büro die nächste Stufe vorab beziffern kann).
    int ReminderLevel, DateOnly? LastRemindedOn, int ReminderFeeCents, int OrgReminderFeeCents,
    // Zahlungen (ADR-0071): Forderung = GrossCents + ReminderFeeCents; bezahlt = Summe der Zahlungen;
    // offen = Forderung − bezahlt (nie negativ).
    long PaidCents, long OpenCents, IReadOnlyList<InvoicePaymentView> Payments);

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

/// <summary>Eine Rechnung in der Kundenakte (Historie + offener Betrag; 0 bei Entwurf/bezahlt/Storno).</summary>
public sealed record CustomerInvoiceRow(
    Guid Id, int? Number, string Status, long GrossCents, long OpenCents,
    DateOnly? IssuedOn, DateOnly? DueOn, DateOnly? PaidOn, DateTimeOffset CreatedAt);

/// <summary>Rechnungen eines Kunden (neueste zuerst) + offener Saldo (davon überfällig).</summary>
public sealed record CustomerInvoices(
    IReadOnlyList<CustomerInvoiceRow> Items, long OpenTotalCents, long OverdueOpenCents);

/// <summary>Eingabe-Position (Entwurf bearbeiten). SourceMaterialId (optional) bucht beim
/// Stellen der Rechnung einen Lager-Abgang.</summary>
public sealed record InvoiceLineInput(string Description, decimal Quantity, int UnitPriceCents, Guid? SourceMaterialId);

public enum CreateInvoiceError { None, NoCustomer, QuoteNotFound, QuoteNotAccepted, QuoteAlreadyInvoiced }

/// <summary>Ausgang von „Entwurf bearbeiten". <c>UnknownMaterial</c> (Zweitprüfung Z-01) = mindestens
/// eine Position verweist auf einen Artikel, den es für diesen Betrieb nicht gibt ⇒ 422.</summary>
public enum UpdateInvoiceDraftResult { Ok, NotFound, NotDraft, UnknownMaterial }

/// <summary>
/// D2 (ADR-0063) — Rechnungen. Erstellen (aus einem angenommenen Angebot ODER frei für einen
/// Kunden), Liste, Detail, Entwurf bearbeiten, Statuswechsel. Die fortlaufende Nummer +
/// Rechnungsdatum + Fälligkeit entstehen ERST bei „gestellt". Geld in Cent, Summen über
/// <see cref="QuoteMath"/> (dieselbe Mathematik wie beim Angebot).
/// </summary>
public sealed class InvoiceRepository(WmDbContext ctx, ITenantContext tenant)
{
    private static DateOnly Today => WmTime.Today();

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
            try
            {
                await ctx.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (
                sourceQuoteId is not null
                && ex.InnerException is Npgsql.PostgresException { SqlState: "23505" } pg
                && pg.ConstraintName == "ux_invoice_source_quote_active")
            {
                // V2-10: Ein gleichzeitiger Aufruf hat aus GENAU diesem Angebot bereits eine
                // (nicht stornierte) Rechnung erzeugt. Der Check oben sah sie unter READ COMMITTED
                // noch nicht; der Unique-Index fängt das Rennen ab. Fachlich derselbe Ausgang wie
                // die App-Prüfung: „Angebot bereits berechnet".
                return (CreateInvoiceError.QuoteAlreadyInvoiced, (Guid?)null);
            }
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

    /// <summary>Buchhaltungs-Export: alle echten Belege (gestellt/bezahlt/storniert; KEINE Entwürfe),
    /// optional auf ein Rechnungsjahr gefiltert, älteste zuerst. Beträge inkl. Zahlungen/Mahngebühr.</summary>
    public Task<IReadOnlyList<Wm.Domain.Sales.Export.InvoiceExportRow>> ForExportAsync(
        int? year, CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<Wm.Domain.Sales.Export.InvoiceExportRow>>(async () =>
        {
            var rows = await ctx.Invoices.AsNoTracking()
                .Where(i => i.Status != InvoiceStatus.Draft)
                .Where(i => year == null || (i.IssuedOn != null && i.IssuedOn.Value.Year == year))
                .Select(i => new
                {
                    i.Number, i.Status, i.TaxRatePercent, i.SmallBusiness, i.CustomerId,
                    i.IssuedOn, i.DueOn, i.PaidOn, i.ReminderFeeCents,
                    Lines = i.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                    Paid = ctx.InvoicePayments.Where(p => p.InvoiceId == i.Id).Sum(p => (long?)p.AmountCents) ?? 0,
                }).ToListAsync(ct);

            var names = await CustomerNames(rows.Select(r => r.CustomerId), ct);
            return rows
                .OrderBy(r => r.IssuedOn ?? DateOnly.MaxValue).ThenBy(r => r.Number ?? int.MaxValue)
                .Select(r =>
                {
                    var net = QuoteMath.SubtotalCents(r.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
                    var tax = QuoteMath.TaxCents(net, r.TaxRatePercent, r.SmallBusiness);
                    var gross = QuoteMath.GrossCents(net, r.TaxRatePercent, r.SmallBusiness);
                    // Z2-7: Bei Storno UND bei Status „bezahlt" keine offene Forderung ausweisen.
                    // Eine über „als bezahlt markieren" (SetStatus Issued→Paid) gesetzte Rechnung hat
                    // KEINEN Zahlungsdatensatz (Paid=0); ohne diese Schranke stünde dieselbe Zeile
                    // zugleich als „bezahlt" UND voll offen — eine Scheinforderung in OP-Liste/Export.
                    var open = r.Status is InvoiceStatus.Cancelled or InvoiceStatus.Paid
                        ? 0 : InvoicePayments.OpenCents(gross + r.ReminderFeeCents, r.Paid);
                    // Konsistenz im Export: Eine als „bezahlt" markierte Rechnung ohne Zahlungsdatensatz
                    // wies „Bezahlt 0,00 / Offen 0,00" aus — verwirrend für die Buchhaltung (bezahlt,
                    // aber nichts bezahlt?). Bei Status „bezahlt" gilt die volle Forderung als beglichen;
                    // erfasste (Teil-)Zahlungen bleiben maßgeblich, wo sie höher sind. Storno unberührt.
                    var paid = r.Status == InvoiceStatus.Paid
                        ? Math.Max(r.Paid, gross + r.ReminderFeeCents) : r.Paid;
                    return new Wm.Domain.Sales.Export.InvoiceExportRow(
                        r.Number, r.IssuedOn, r.DueOn, names.GetValueOrDefault(r.CustomerId, "—"),
                        net, tax, gross, r.ReminderFeeCents, paid, open, r.PaidOn, Wire(r.Status));
                }).ToList();
        }, ct);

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
                    // Bereits eingegangene (Teil-)Zahlungen mindern den offenen Betrag.
                    Paid = ctx.InvoicePayments.Where(p => p.InvoiceId == i.Id).Sum(p => (long?)p.AmountCents) ?? 0,
                }).ToListAsync(ct);

            var names = await CustomerNames(rows.Select(r => r.CustomerId), ct);
            var items = rows.Select(r =>
            {
                var sub = QuoteMath.SubtotalCents(r.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
                var gross = QuoteMath.GrossCents(sub, r.TaxRatePercent, r.SmallBusiness);
                var open = InvoicePayments.OpenCents(gross + r.ReminderFeeCents, r.Paid);
                return new OpenInvoiceRow(
                    r.Id, r.Number, names.GetValueOrDefault(r.CustomerId, "—"),
                    gross, r.ReminderFeeCents, open,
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

    /// <summary>Rechnungen eines Kunden für die Kundenakte (neueste zuerst) inkl. offenem Betrag je
    /// Rechnung und Saldo. „Offen" nur bei gestellten Rechnungen (Forderung − Zahlungen); Entwurf/
    /// bezahlt/storniert = 0.</summary>
    public Task<CustomerInvoices> ByCustomerAsync(Guid customerId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var today = Today;
            var rows = await ctx.Invoices.AsNoTracking()
                .Where(i => i.CustomerId == customerId)
                .Select(i => new
                {
                    i.Id, i.Number, i.Status, i.TaxRatePercent, i.SmallBusiness, i.ReminderFeeCents,
                    i.IssuedOn, i.DueOn, i.PaidOn, i.CreatedAt,
                    Lines = i.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                    Paid = ctx.InvoicePayments.Where(p => p.InvoiceId == i.Id).Sum(p => (long?)p.AmountCents) ?? 0,
                }).ToListAsync(ct);

            var items = rows
                .OrderByDescending(r => r.CreatedAt)
                .Select(r =>
                {
                    var sub = QuoteMath.SubtotalCents(r.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
                    var gross = QuoteMath.GrossCents(sub, r.TaxRatePercent, r.SmallBusiness);
                    var open = r.Status == InvoiceStatus.Issued
                        ? InvoicePayments.OpenCents(gross + r.ReminderFeeCents, r.Paid) : 0;
                    return new CustomerInvoiceRow(
                        r.Id, r.Number, Wire(r.Status), gross, open, r.IssuedOn, r.DueOn, r.PaidOn, r.CreatedAt);
                }).ToList();

            var openTotal = items.Sum(x => x.OpenCents);
            var overdueOpen = items.Where(x => x.OpenCents > 0 && x.DueOn is { } d && d < today).Sum(x => x.OpenCents);
            return new CustomerInvoices(items, openTotal, overdueOpen);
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
            // Zahlungen (neueste zuerst) + bezahlt/offen.
            var payments = await ctx.InvoicePayments.AsNoTracking()
                .Where(p => p.InvoiceId == id).OrderByDescending(p => p.PaidOn).ThenByDescending(p => p.CreatedAt)
                .Select(p => new InvoicePaymentView(p.Id, p.AmountCents, p.PaidOn, p.Note))
                .ToListAsync(ct);
            var lines = i.Lines.Select(l => new InvoiceLineView(
                l.Id, l.Position, l.Description, l.Quantity, l.UnitPriceCents,
                QuoteMath.LineCents(l.Quantity, l.UnitPriceCents), l.SourceMaterialId)).ToList();
            var sub = QuoteMath.SubtotalCents(i.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
            var gross = QuoteMath.GrossCents(sub, i.TaxRatePercent, i.SmallBusiness);
            var total = gross + i.ReminderFeeCents;
            var paid = InvoicePayments.PaidCents(payments.Select(p => p.AmountCents));
            // Z3-1 (Geschwister von Z2-7): bei Status Storno UND Bezahlt ist Offen=0 — analog zu
            // ForExportAsync/ByCustomerAsync. Eine per „als bezahlt markieren" (Issued→Paid) gesetzte
            // Rechnung hat KEINEN Zahlungsdatensatz (paid=0); ohne diesen Guard zeigte die Detailseite
            // „Offen: <voll>" in Rot und böte trotz Status „Bezahlt" erneut die Zahlungserfassung an.
            var open = i.Status is InvoiceStatus.Cancelled or InvoiceStatus.Paid
                ? 0 : InvoicePayments.OpenCents(total, paid);
            return new InvoiceDetail(i.Id, i.Number, i.CustomerId, name, email, Wire(i.Status),
                i.TaxRatePercent, i.SmallBusiness, i.PaymentTermDays, i.Title, i.Notes, i.SourceQuoteId,
                i.IssuedOn, i.DueOn, i.PaidOn, i.CreatedAt, lines,
                sub, QuoteMath.TaxCents(sub, i.TaxRatePercent, i.SmallBusiness), gross,
                i.ReminderLevel, i.LastRemindedOn, i.ReminderFeeCents, orgFee,
                paid, open, payments);
        }, ct);

    /// <summary>Entwurf bearbeiten: Betreff/Notiz + Positionen ersetzen. Nur im Status
    /// „Entwurf" (sonst false ⇒ 409). Unbekannte Id ⇒ null.</summary>
    public Task<UpdateInvoiceDraftResult> UpdateDraftAsync(
        Guid id, string? title, string? notes, IReadOnlyList<InvoiceLineInput> lines, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var inv = await ctx.Invoices.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (inv is null) return UpdateInvoiceDraftResult.NotFound;
            if (inv.Status != InvoiceStatus.Draft) return UpdateInvoiceDraftResult.NotDraft;

            // Zweitprüfung Etappe 1 (Z-01): sourceMaterialId kommt aus dem Request und ist ein
            // Fremdschlüssel auf material(id) — ein EINSPALTIGER, den PostgreSQL als Eigentümer und
            // damit unter Umgehung von RLS prüft. Ungeprüft landete deshalb die Material-Id eines
            // FREMDEN Betriebs in der eigenen Rechnungsposition (bewiesen in MandantenAngriffTests),
            // und eine erfundene Id kam als nacktes 500 heraus. Beim Stellen der Rechnung wird auf
            // diese Id ein Lagerabgang gebucht — ein Verweis ins Nichts ist also auch fachlich
            // wertlos: die Position behauptet Materialverbrauch, der nie einem Artikel zugeht.
            var materialIds = lines.Where(l => l.SourceMaterialId is not null)
                .Select(l => l.SourceMaterialId!.Value).Distinct().ToList();
            if (materialIds.Count > 0)
            {
                var vorhanden = await ctx.Materials.AsNoTracking()
                    .Where(m => materialIds.Contains(m.Id)).CountAsync(ct);
                if (vorhanden != materialIds.Count) return UpdateInvoiceDraftResult.UnknownMaterial;
            }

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
            return UpdateInvoiceDraftResult.Ok;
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

                // Prüfbefund P-13: Den Übergang Entwurf→Gestellt BEDINGT beanspruchen, BEVOR eine
                // Nummer gezogen wird. Vorher las die Methode den Status ungesperrt und schrieb
                // unbedingt: Bei zwei gleichzeitigen „Rechnung stellen" zog der zweite Aufruf nach
                // dem Commit des ersten eine NEUE Nummer und überschrieb die erste — die erste
                // Nummer existierte danach nie (Lücke im Nummernkreis, GoBD-relevant), und der
                // Material-Abgang wurde doppelt gebucht.
                // Dieses UPDATE trifft genau dann eine Zeile, wenn die Rechnung JETZT noch Entwurf
                // ist; es sperrt sie zugleich für den Rest der Transaktion. Wer 0 Zeilen trifft,
                // hat das Rennen verloren und bricht ab, ohne eine Nummer zu verbrauchen.
                var beansprucht = await ctx.Invoices
                    .Where(x => x.Id == id && x.Status == InvoiceStatus.Draft)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, InvoiceStatus.Issued), ct);
                if (beansprucht == 0) return SetInvoiceStatusResult.Forbidden;

                // Fortlaufende Rechnungsnummer atomar vergeben (Review-Fix F3).
                inv.Number = await OrgCounters.NextInvoiceNumberAsync(ctx, tenant.RequiredOrganizationId, ct);
                inv.IssuedOn = Today;
                inv.DueOn = Today.AddDays(inv.PaymentTermDays);

                // D3b: Material-Positionen buchen jetzt einen Lager-Abgang (Material verbraucht).
                // Bewusst OHNE Negativ-Sperre — das Material wurde am Auftrag real verwendet;
                // ein Zählfehler wird per Korrektur bereinigt, die Rechnung bildet die Realität ab.
                var matLines = await ctx.InvoiceLines
                    .Where(l => l.InvoiceId == id && l.SourceMaterialId != null)
                    .Select(l => new { MaterialId = l.SourceMaterialId!.Value, l.Quantity })
                    .ToListAsync(ct);
                // Materialzeilen in FESTER (sortierter) Reihenfolge sperren ⇒ konsistente
                // Sperr-Ordnung über gleichzeitige Rechnungsstellungen, die dasselbe Material
                // teilen (verhindert Lost-Update auf dem Bestand UND Deadlocks). Negativbestand
                // bleibt hier BEWUSST erlaubt (s. o.) — die Sperre schützt nur die Zähl-Konsistenz.
                foreach (var group in matLines.GroupBy(l => l.MaterialId).OrderBy(g => g.Key))
                {
                    var qty = group.Sum(x => x.Quantity);
                    await ctx.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT 1 FROM material WHERE id = {group.Key} FOR UPDATE", ct);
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

    /// <summary>Zahlungen (ADR-0071) — Forderung (brutto + Mahngebühr) einer Rechnung im Tenant-Scope.
    /// null ⇒ unbekannt.</summary>
    private async Task<(InvoiceStatus Status, long Total)?> InvoiceTotal(Guid id, CancellationToken ct)
    {
        var i = await ctx.Invoices.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Status, x.TaxRatePercent, x.SmallBusiness, x.ReminderFeeCents,
                Lines = x.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
            }).SingleOrDefaultAsync(ct);
        if (i is null) return null;
        var sub = QuoteMath.SubtotalCents(i.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
        return (i.Status, QuoteMath.GrossCents(sub, i.TaxRatePercent, i.SmallBusiness) + i.ReminderFeeCents);
    }

    /// <summary>Zahlung (Teil oder voll) erfassen. Nur bei gestellter/bezahlter Rechnung (nicht Entwurf/
    /// storniert). Deckt die Summe die Forderung, wird die Rechnung automatisch „bezahlt" (Zahldatum =
    /// spätestes Zahlungsdatum). null ⇒ unbekannt; false ⇒ falscher Status (Entwurf/storniert).</summary>
    public Task<bool?> AddPaymentAsync(
        Guid invoiceId, int amountCents, DateOnly paidOn, string? note, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var head = await InvoiceTotal(invoiceId, ct);
            if (head is null) return (bool?)null;
            if (head.Value.Status is InvoiceStatus.Draft or InvoiceStatus.Cancelled) return false;

            ctx.InvoicePayments.Add(new InvoicePayment
            {
                Id = Guid.NewGuid(), InvoiceId = invoiceId,
                AmountCents = amountCents, PaidOn = paidOn, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            });
            await ctx.SaveChangesAsync(ct);
            await ReconcilePaidStatus(invoiceId, head.Value.Total, ct);
            return true;
        }, ct);

    /// <summary>Eine Zahlung löschen (Korrektur). Fällt die Rechnung dadurch unter die Forderung
    /// zurück, wird „bezahlt" aufgehoben (zurück auf „gestellt"). null ⇒ Zahlung/Rechnung unbekannt.</summary>
    public Task<bool?> DeletePaymentAsync(Guid invoiceId, Guid paymentId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var affected = await ctx.InvoicePayments
                .Where(p => p.Id == paymentId && p.InvoiceId == invoiceId)
                .ExecuteDeleteAsync(ct);
            if (affected == 0) return (bool?)null;

            var head = await InvoiceTotal(invoiceId, ct);
            if (head is not null) await ReconcilePaidStatus(invoiceId, head.Value.Total, ct);
            return true;
        }, ct);

    /// <summary>Setzt „bezahlt"/„gestellt" + Zahldatum passend zur Zahlungssumme. Der Übergang
    /// bezahlt→gestellt bei einer Korrektur läuft bewusst am Zustandsautomaten vorbei (interne
    /// Berichtigung, kein nutzergetriebener Statuswechsel).</summary>
    private async Task ReconcilePaidStatus(Guid invoiceId, long total, CancellationToken ct)
    {
        var pays = await ctx.InvoicePayments.Where(p => p.InvoiceId == invoiceId)
            .Select(p => new { p.AmountCents, p.PaidOn }).ToListAsync(ct);
        var paid = InvoicePayments.PaidCents(pays.Select(p => p.AmountCents));
        var inv = await ctx.Invoices.SingleAsync(x => x.Id == invoiceId, ct);
        if (inv.Status is InvoiceStatus.Draft or InvoiceStatus.Cancelled) return;   // nie automatisch berühren

        if (InvoicePayments.IsFullyPaid(total, paid))
        {
            inv.Status = InvoiceStatus.Paid;
            inv.PaidOn = pays.Max(p => p.PaidOn);
        }
        else if (inv.Status == InvoiceStatus.Paid)
        {
            inv.Status = InvoiceStatus.Issued;   // Korrektur: Forderung wieder offen
            inv.PaidOn = null;
        }
        await ctx.SaveChangesAsync(ct);
    }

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
