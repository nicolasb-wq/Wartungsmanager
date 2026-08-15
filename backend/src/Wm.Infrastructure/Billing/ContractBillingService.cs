using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Billing;

/// <summary>Ergebnis einer einzelnen Vertrags-Abrechnung.</summary>
public enum ContractBillingResult { Billed, Nothing, NotActive, NotFound, AlreadyBilled }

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
public sealed class ContractBillingService(
    WmDbContext ctx, ITenantContext tenant, ILogger<ContractBillingService> logger)
{
    /// <summary>Job-Lauf: alle aktiven Verträge, deren Abrechnung fällig ist (Termin ≤ heute), einmal
    /// abrechnen. JEDER Vertrag wird in EINER EIGENEN Transaktion abgerechnet (Verbesserung zu F3): ein
    /// einzelner Fehler (z. B. Nummernkonflikt) verwirft nur diesen Vertrag und wird protokolliert —
    /// nicht mehr der ganze Org-Lauf.</summary>
    public async Task<ContractBillingRunSummary> RunDueAsync(DateOnly today, CancellationToken ct = default)
    {
        // Prüfbefund P-12: Zuerst abgelaufene Verträge in den Endzustand überführen. Maßstab ist das
        // LAUFZEITENDE (EndOn < heute), NICHT „fertig abgerechnet" — ein Jahresvertrag ist nach der
        // ersten Jahresrechnung vollständig fakturiert, läuft aber noch. Ohne diesen Schritt blieb ein
        // ausgelaufener Vertrag für immer „aktiv" und zählte dauerhaft in MRR/ARR mit; der Status
        // 'expired' existierte im Enum, in der Übergangstabelle und im PDF-Label, wurde aber nirgends
        // gesetzt. Auto-Verlängerer sind nicht betroffen: die schieben EndOn beim Abrechnen weiter.
        await ExpireEndedAsync(today, ct);

        // Fällige aktive Verträge — aber NUR wenn der Kunde nicht (soft-)gelöscht/anonymisiert ist
        // (Review-Fix F2). Customer hat KEINEN globalen Soft-Delete-Filter, daher hier explizit prüfen.
        var dueIds = await ctx.InTxAsync(() => ctx.ServiceContracts.AsNoTracking()
            .Where(c => c.Status == ContractStatus.Active && c.NextInvoiceOn != null && c.NextInvoiceOn <= today
                && ctx.Customers.Any(cu => cu.Id == c.CustomerId && cu.DeletedAt == null))
            .OrderBy(c => c.NextInvoiceOn).Select(c => c.Id).ToListAsync(ct), ct);

        var paymentTermDays = await ctx.InTxAsync(() => ctx.Organizations.AsNoTracking()
            .Where(o => o.Id == tenant.RequiredOrganizationId).Select(o => o.DefaultPaymentTermDays).SingleAsync(ct), ct);

        int invoiced = 0;
        foreach (var id in dueIds)
        {
            try
            {
                var billed = await ctx.InTxAsync(async () =>
                {
                    var c = await ctx.ServiceContracts.SingleAsync(x => x.Id == id, ct);
                    var ok = await BillOne(c, paymentTermDays, today, ct);
                    if (ok) await ctx.SaveChangesAsync(ct);
                    return ok;
                }, ct);
                if (billed) invoiced++;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Vertragsabrechnung für Vertrag {ContractId} fehlgeschlagen — übersprungen.", id);
            }
        }
        return new ContractBillingRunSummary(dueIds.Count, invoiced);
    }

    /// <summary>Setzt aktive Verträge, deren Laufzeit vorbei ist, auf „ausgelaufen" (Prüfbefund P-12).
    /// Idempotent: läuft der Job mehrfach, ändert sich nach dem ersten Mal nichts mehr.</summary>
    public Task<int> ExpireEndedAsync(DateOnly today, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.ServiceContracts
            // Nur Verträge auslaufen lassen, die NICHTS mehr schulden. Ein durch einen verzögerten
            // Job (Ausfall über Tage) noch nicht fakturierter Schlusszeitraum (NextInvoiceOn ≤ heute)
            // würde sonst zuerst „ausgelaufen" und dann von der Fällig-Auswahl (Status==Active)
            // übersprungen — die letzte Rechnung ginge STILL verloren (Umsatzverlust). Erst fertig
            // abrechnen (NextInvoiceOn wird beim Abrechnen der Schlussperiode null bzw. rückt in die
            // Zukunft), dann auslaufen. Der Regelbetrieb (täglicher Lauf) ist nicht betroffen.
            .Where(c => c.Status == ContractStatus.Active && c.EndOn != null && c.EndOn < today
                && (c.NextInvoiceOn == null || c.NextInvoiceOn > today))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, ContractStatus.Expired), ct), ct);

    /// <summary>„Jetzt abrechnen" (manuell): rechnet die anstehende Periode eines aktiven Vertrags sofort ab,
    /// unabhängig davon, ob der Termin schon erreicht ist. Nothing ⇒ nichts abzurechnen (kein Termin).</summary>
    public Task<ContractBillingResult> BillNowAsync(Guid contractId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var c = await ctx.ServiceContracts.SingleOrDefaultAsync(x => x.Id == contractId, ct);
            if (c is null) return ContractBillingResult.NotFound;
            if (c.Status != ContractStatus.Active) return ContractBillingResult.NotActive;
            if (c.NextInvoiceOn is null) return ContractBillingResult.Nothing;
            // Kein Abrechnen gegen (soft-)gelöschte Kunden (Review-Fix F2).
            if (!await ctx.Customers.AnyAsync(cu => cu.Id == c.CustomerId && cu.DeletedAt == null, ct))
                return ContractBillingResult.NotActive;

            var paymentTermDays = await ctx.Organizations.AsNoTracking()
                .Where(o => o.Id == tenant.RequiredOrganizationId).Select(o => o.DefaultPaymentTermDays).SingleAsync(ct);
            await BillOne(c, paymentTermDays, Wm.Infrastructure.Common.WmTime.Today(), ct);
            try
            {
                await ctx.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (
                ex.InnerException is Npgsql.PostgresException { SqlState: "23505" } pg
                && pg.ConstraintName == "ux_invoice_contract_period")
            {
                // P-10: Ein anderer Aufruf (zweiter Tab oder der Nachtjob) war schneller und hat
                // GENAU diese Periode bereits abgerechnet. Das ist kein Fehler, sondern der
                // gewünschte Ausgang — melden und nichts doppelt erzeugen.
                return ContractBillingResult.AlreadyBilled;
            }
            return ContractBillingResult.Billed;
        }, ct);

    /// <summary>Erzeugt eine gestellte Rechnung für die anstehende Periode und rückt den Vertrag weiter.
    /// Fügt die Rechnung dem Change-Tracker hinzu; der Aufrufer speichert. false ⇒ nichts fällig.
    /// <paramref name="today"/> ist der Berliner Kalendertag des Laufs; er deckelt das Rechnungsdatum.</summary>
    private async Task<bool> BillOne(ServiceContract c, int paymentTermDays, DateOnly today, CancellationToken ct)
    {
        if (c.NextInvoiceOn is not { } periodStart) return false;

        // Periodengrenze DRIFTFREI vom Vertragsbeginn ableiten (Review-Fix F1) — verhindert eine
        // überzählige Schlussperiode bei Verträgen mit Beginn am 29.–31.
        var anchor = c.StartOn ?? periodStart;
        var next = ContractMath.NextInvoiceAfter(anchor, periodStart, c.BillingInterval);
        var periodEnd = next.AddDays(-1);
        var zeitraum = $"{periodStart:dd.MM.yyyy}–{periodEnd:dd.MM.yyyy}";

        // Rechnungsdatum = AUSSTELLUNGSTAG, nie ein Zukunftsdatum (GoBD): „Jetzt abrechnen" darf eine
        // noch nicht fällige Periode vorab fakturieren (Zeitraum liegt dann in der Zukunft), aber das
        // Rechnungsdatum ist der Tag der Ausstellung — sonst trüge ein reales, fortlaufend nummeriertes
        // Beleg ein Datum in der Zukunft (falsches Steuerjahr im Export, Nummern außer der Reihe). Der
        // Nachtlauf hat periodStart ≤ heute, ihn ändert der Deckel nicht. periodStart bleibt Zeitraum-
        // Etikett UND Idempotenz-Schlüssel (BilledPeriodStart / ux_invoice_contract_period).
        var issuedOn = periodStart <= today ? periodStart : today;

        // Fortlaufende Rechnungsnummer atomar vergeben (Review-Fix F3).
        var number = await OrgCounters.NextInvoiceNumberAsync(ctx, tenant.RequiredOrganizationId, ct);
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(), CustomerId = c.CustomerId,
            Status = InvoiceStatus.Issued, TaxRatePercent = c.TaxRatePercent, SmallBusiness = c.SmallBusiness,
            PaymentTermDays = paymentTermDays,
            Title = $"Wartungsvertrag Nr. {c.Number} — {zeitraum}",
            Number = number, IssuedOn = issuedOn, DueOn = issuedOn.AddDays(paymentTermDays),
            // Prüfbefund P-10: Herkunft + abgedeckte Periode. Der eindeutige Teilindex aus
            // Migration 051 macht daraus die Idempotenz-Garantie — eine zweite Rechnung für
            // dieselbe Periode ist auf DB-Ebene nicht speicherbar, egal wie viele Prozesse
            // es gleichzeitig versuchen.
            SourceContractId = c.Id, BilledPeriodStart = periodStart,
        };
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
                // Prüfbefund P-12: Hier NICHT auf „ausgelaufen" setzen. „Vollständig abgerechnet" ist
                // etwas anderes als „Laufzeit vorbei": ein Jahresvertrag, jährlich im Voraus fakturiert,
                // ist am ersten Tag fertig abgerechnet, läuft aber noch zwölf Monate weiter. Den
                // Zustandswechsel macht ExpireEndedAsync anhand von EndOn < heute.
            }
        }
        else
        {
            c.NextInvoiceOn = next;
        }
        return true;
    }
}
