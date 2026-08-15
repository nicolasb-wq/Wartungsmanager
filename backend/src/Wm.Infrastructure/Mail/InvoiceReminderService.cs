using Microsoft.Extensions.Logging;
using Wm.Infrastructure.Common;
using Microsoft.EntityFrameworkCore;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;

namespace Wm.Infrastructure.Mail;

/// <summary>Ergebnis eines Mahn-Versands. <see cref="Status"/> unterscheidet Erfolg/Testmodus von
/// den fachlichen Ablehnungen (nicht gestellt / nicht überfällig / kein Empfänger).</summary>
public enum ReminderStatus { Sent, RedirectedTestMode, NoRecipient, NotFound, NotIssued, NotOverdue }

/// <summary>Mahn-Ergebnis inkl. der Stufe, auf die eskaliert wurde, der fälligen Mahngebühr und der
/// Gesamtforderung (Rechnungsbetrag + Gebühr) — für Anzeige und Audit.</summary>
public sealed record ReminderResult(
    ReminderStatus Status, string? SentTo, int Level, string StageLabel, int FeeCents, long TotalCents,
    bool RealDelivery = true);

/// <summary>Ergebnis einer Sammel-Mahnung (ADR-0075): wie viele überfällige Rechnungen mahnt/umgeleitet
/// wurden, wie viele mangels Empfänger übersprungen und wie viele fehlschlugen.</summary>
public sealed record ReminderRunSummary(
    int Total, int Sent, int RedirectedTestMode, int NoRecipient, int Failed);

/// <summary>
/// Mahnwesen (ADR-0070) — verschickt manuell eine Mahnung zu einer überfälligen Rechnung
/// (Status „gestellt", Fälligkeit überschritten) und führt den Mahnstand fort. Jeder Aufruf
/// eskaliert eine Stufe (Zahlungserinnerung → 1. Mahnung → 2. Mahnung, gedeckelt) und setzt die
/// deterministische Mahngebühr (<see cref="Dunning"/>). Der eigentliche Versand (Empfänger,
/// Testmodus-Umleitung an die Betriebsadresse, Rechnungs-PDF im Anhang) läuft über den bestehenden
/// <see cref="DocumentMailService"/>. Persistiert wird der neue Mahnstand ERST nach erfolgreichem
/// Versand — schlägt der Versand mangels Empfänger fehl, bleibt die Stufe unverändert (erneut
/// versuchbar). Alles im Tenant-Scope des Requests (RLS).
/// </summary>
public sealed class InvoiceReminderService(
    WmDbContext ctx, DocumentMailService mail, ILogger<InvoiceReminderService> logger)
{
    private static DateOnly Today => WmTime.Today();

    /// <summary>Mindestabstand (Tage) zwischen zwei Mahnungen derselben Rechnung in der Sammel-Mahnung
    /// (Review-Fix F7) — verhindert, dass mehrfaches Auslösen am selben/nahen Tag die Stufe unkontrolliert
    /// hochtreibt und verfrüht Mahngebühren bucht. Einzel-Mahnung (Detailseite) bleibt unberührt.</summary>
    private const int MinReminderIntervalDays = 7;

    /// <summary>Sammel-Mahnung (ADR-0075): mahnt ALLE überfälligen, gestellten Rechnungen (jede eine
    /// Stufe weiter) mit dem server-seitigen Standardtext. Gibt eine Zusammenfassung zurück.</summary>
    public async Task<ReminderRunSummary> RunOverdueRemindersAsync(CancellationToken ct = default)
    {
        var today = Today;
        var cutoff = today.AddDays(-MinReminderIntervalDays);
        var ids = await ctx.InTxAsync(() => ctx.Invoices.AsNoTracking()
            .Where(i => i.Status == InvoiceStatus.Issued && i.DueOn != null && i.DueOn < today
                && (i.LastRemindedOn == null || i.LastRemindedOn < cutoff))   // F7: Kadenz-Schutz
            .OrderBy(i => i.DueOn).Select(i => i.Id).ToListAsync(ct));

        int sent = 0, testmode = 0, noRecipient = 0, failed = 0;
        foreach (var id in ids)
        {
            // Zweitprüfung Etappe 0: JEDE Rechnung einzeln absichern. Vorher riss eine einzige
            // Ausnahme (typisch: PDF-Erzeugung nicht verfügbar) den KOMPLETTEN Sammellauf ab —
            // die restlichen überfälligen Rechnungen wurden dann stillschweigend nicht gemahnt,
            // und der Aufrufer bekam einen 500 statt einer Zusammenfassung. Dasselbe Muster wie
            // bei der Vertragsabrechnung (ein Vertrag scheitert ⇒ nur dieser wird übersprungen).
            try
            {
                var r = await SendDefaultAsync(id, ct);
                switch (r.Status)
                {
                    case ReminderStatus.Sent: sent++; break;
                    case ReminderStatus.RedirectedTestMode: testmode++; break;
                    case ReminderStatus.NoRecipient: noRecipient++; break;
                    // LOW-Befund: eine 0-€-/vollständig beglichene Rechnung, die (degeneriert) noch
                    // als gestellt+überfällig vorgefiltert wurde, liefert NotOverdue/NotIssued — das
                    // ist NICHTS zu mahnen (stiller No-op), KEIN Fehlschlag. Nicht als 'failed'
                    // zählen, sonst läse sich ein sauberer Lauf fälschlich als teilweise gescheitert.
                    case ReminderStatus.NotOverdue:
                    case ReminderStatus.NotIssued: break;
                    default: failed++; break;   // echte Fehler (z. B. NotFound) bleiben Fehlschläge
                }
            }
            catch (Exception ex)
            {
                failed++;
                logger.LogError(ex, "Mahnung für Rechnung {InvoiceId} fehlgeschlagen — übersprungen.", id);
            }
        }
        return new ReminderRunSummary(ids.Count, sent, testmode, noRecipient, failed);
    }

    /// <summary>Mahnt eine überfällige Rechnung mit dem server-seitigen Standardtext (für die
    /// Sammel-Mahnung; Beträge/Stufe werden von <see cref="SendAsync"/> maßgeblich neu berechnet).</summary>
    public async Task<ReminderResult> SendDefaultAsync(Guid invoiceId, CancellationToken ct = default)
    {
        var h = await ctx.InTxAsync(async () => await (
            from i in ctx.Invoices.AsNoTracking()
            join o in ctx.Organizations.AsNoTracking() on i.OrganizationId equals o.Id
            where i.Id == invoiceId
            select new
            {
                i.Number, i.DueOn, i.ReminderLevel, i.TaxRatePercent, i.SmallBusiness,
                OrgName = o.Name, OrgFee = o.ReminderFeeCents,
                Lines = i.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                // Z2-6: Teilzahlungen fließen in den STANDARDTEXT ein — sonst mahnt die Sammel-Mahnung
                // den vollen Bruttobetrag. (SendAsync rechnete den offenen Betrag nur für Rückgabe/
                // Schranke, baute aber den Body NICHT neu — er kommt fertig von hier.)
                PaidCents = ctx.InvoicePayments.Where(p => p.InvoiceId == i.Id)
                                .Sum(p => (long?)p.AmountCents) ?? 0,
            }).SingleOrDefaultAsync(ct), ct);
        if (h is null) return new ReminderResult(ReminderStatus.NotFound, null, 0, Dunning.StageLabel(0), 0, 0);

        var sub = QuoteMath.SubtotalCents(h.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
        var gross = QuoteMath.GrossCents(sub, h.TaxRatePercent, h.SmallBusiness);
        var nextLevel = Dunning.NextLevel(h.ReminderLevel);
        var fee = Dunning.FeeCents(nextLevel, h.OrgFee);
        var (subject, body) = ReminderText.Build(h.OrgName, h.Number, nextLevel, gross, fee, h.PaidCents, h.DueOn);
        return await SendAsync(invoiceId, null, subject, body, ct);
    }

    public async Task<ReminderResult> SendAsync(
        Guid invoiceId, string? requestedTo, string subject, string body, CancellationToken ct = default)
    {
        // 1. Mahnfähigkeit + Beträge im Org-Scope ermitteln (Beleg + Org-Gebühr + Positionen).
        var head = await ctx.InTxAsync(async () => await (
            from i in ctx.Invoices.AsNoTracking()
            join o in ctx.Organizations.AsNoTracking() on i.OrganizationId equals o.Id
            where i.Id == invoiceId
            select new
            {
                i.Status, i.DueOn, i.ReminderLevel, i.LastRemindedOn, i.TaxRatePercent, i.SmallBusiness,
                OrgFee = o.ReminderFeeCents,
                Lines = i.Lines.Select(l => new { l.Quantity, l.UnitPriceCents }).ToList(),
                // Prüfbefund P-08: Teilzahlungen MÜSSEN in die Mahnung einfließen. Ohne sie forderte
                // das Mahnschreiben den vollen Rechnungsbetrag — bei 1.190 € Rechnung und 1.000 €
                // Anzahlung wurden 1.195 € statt 195 € gemahnt. OpenItemsAsync rechnet längst richtig.
                PaidCents = ctx.InvoicePayments.Where(p => p.InvoiceId == i.Id)
                                .Sum(p => (long?)p.AmountCents) ?? 0,
            }).SingleOrDefaultAsync(ct), ct);

        if (head is null)
            return new ReminderResult(ReminderStatus.NotFound, null, 0, Dunning.StageLabel(0), 0, 0);

        var sub = QuoteMath.SubtotalCents(head.Lines.Select(l => (l.Quantity, l.UnitPriceCents)));
        var gross = QuoteMath.GrossCents(sub, head.TaxRatePercent, head.SmallBusiness);

        var nextLevel = Dunning.NextLevel(head.ReminderLevel);
        var fee = Dunning.FeeCents(nextLevel, head.OrgFee);
        // Gemahnt wird die OFFENE Forderung (Rechnung + Mahngebühr − bereits gezahlt), nie der Bruttobetrag.
        var total = InvoicePayments.OpenCents(gross + fee, head.PaidCents);
        var label = Dunning.StageLabel(nextLevel);

        // Nur eine gestellte, überfällige Rechnung wird gemahnt (Entwurf/bezahlt/storniert nicht).
        if (head.Status != InvoiceStatus.Issued)
            return new ReminderResult(ReminderStatus.NotIssued, null, nextLevel, label, fee, total);
        if (head.DueOn is not { } due || due >= Today)
            return new ReminderResult(ReminderStatus.NotOverdue, null, nextLevel, label, fee, total);
        // P-09: Ist nichts mehr offen (voll bezahlt, oder 0-€-Beleg), gibt es nichts zu mahnen.
        // Ohne diese Schranke eskalierte eine 0-€-Rechnung Stufe für Stufe und erzeugte über die
        // Mahngebühr eine Forderung aus dem Nichts.
        if (total <= 0)
            return new ReminderResult(ReminderStatus.NotOverdue, null, nextLevel, label, fee, total);

        // 2. Kadenz-Marker VORAB claimen (Prüfbefund: at-least-once-Lücke). LastRemindedOn ist der
        // Dedup-/Kadenz-Schlüssel des Sammel-Mahnlaufs (RunOverdueRemindersAsync filtert darauf). Ihn
        // VOR dem Versand zu setzen bedeutet: scheitert die Stufen-/Gebühren-Fortschreibung NACH einem
        // erfolgreichen Versand (transienter DB-Fehler), überspringt der nächste Lauf diese Rechnung
        // (Kadenz greift) statt DENSELBEN Mahnbrief ERNEUT zu schicken. Ging kein Brief raus, wird der
        // Marker unten wieder zurückgesetzt (kein Verlust, keine verfrühte Kadenz-Sperre).
        await SetLastRemindedAsync(invoiceId, Today, ct);

        // 3. Versenden (Empfänger/Testmodus/PDF über den Beleg-Mailweg).
        DocumentMailResult sendResult;
        try
        {
            sendResult = await mail.SendAsync(DocumentKind.Invoice, invoiceId, requestedTo, subject, body, ct);
        }
        catch
        {
            await SetLastRemindedAsync(invoiceId, head.LastRemindedOn, ct);   // kein Brief ⇒ Marker zurück
            throw;
        }
        switch (sendResult.Status)
        {
            case DocumentMailStatus.NotFound:
                await SetLastRemindedAsync(invoiceId, head.LastRemindedOn, ct);
                return new ReminderResult(ReminderStatus.NotFound, null, nextLevel, label, fee, total);
            case DocumentMailStatus.NoRecipient:
                // Kein Empfänger ⇒ NICHT eskalieren (Stufe bleibt, erneut versuchbar) ⇒ Marker zurück.
                await SetLastRemindedAsync(invoiceId, head.LastRemindedOn, ct);
                return new ReminderResult(ReminderStatus.NoRecipient, null, nextLevel, label, fee, total);
        }

        // 4. Mahnstufe + Gebühr fortschreiben (LastRemindedOn ist schon gesetzt). Schlägt DAS fehl,
        // verhindert der bereits gesetzte Marker die Dublette: der nächste Sammel-Lauf überspringt die
        // Rechnung, statt den Brief erneut zu schicken (Eskalation holt der Folgelauf sauber nach).
        await ctx.InTxAsync(async () =>
        {
            await ctx.Invoices.Where(x => x.Id == invoiceId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.ReminderLevel, nextLevel)
                    .SetProperty(x => x.ReminderFeeCents, fee), ct);
            return 0;
        }, ct);

        var status = sendResult.Status == DocumentMailStatus.RedirectedTestMode
            ? ReminderStatus.RedirectedTestMode : ReminderStatus.Sent;
        // Z-02: Ohne echten Versand ist der eskalierte Mahnstand samt Gebühr eine Buchung ohne Brief.
        // In Produktion unmöglich (Startabbruch ohne Mail:Host); in Entwicklung/Test laut protokollieren,
        // damit niemand einen Logging-Lauf für echten Versand hält.
        if (!sendResult.RealDelivery)
            logger.LogWarning(
                "Mahnstufe {Level} und Mahngebühr für Rechnung {InvoiceId} wurden fortgeschrieben, "
                + "OHNE dass eine Mail rausging (kein SMTP konfiguriert).", nextLevel, invoiceId);
        return new ReminderResult(status, sendResult.SentTo, nextLevel, label, fee, total,
            sendResult.RealDelivery);
    }

    /// <summary>Setzt NUR den Kadenz-Marker <c>LastRemindedOn</c> (im Org-Scope/RLS). Wird zum
    /// Vorab-Claim (auf heute) und zum Zurücksetzen (auf den alten Wert, wenn kein Brief rausging)
    /// des zweistufigen Mahnversands genutzt.</summary>
    private Task SetLastRemindedAsync(Guid invoiceId, DateOnly? value, CancellationToken ct)
        => ctx.InTxAsync(async () =>
        {
            await ctx.Invoices.Where(x => x.Id == invoiceId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastRemindedOn, value), ct);
            return 0;
        }, ct);
}
