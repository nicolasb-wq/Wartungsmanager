using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wm.Domain.Messaging.Application;
using Wm.Domain.Sales;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Billing;

/// <summary>Zusammenfassung eines Erinnerungslaufs (fällige Verträge + ob eine Mail rausging).</summary>
public sealed record ContractReminderRunSummary(int Due, bool Mailed);

/// <summary>
/// Wartungsverträge (ADR-0076, P9) — Ablauf-/Kündigungs-Erinnerung. Ein aktiver Vertrag läuft in die
/// Kündigungsfrist, wenn <c>Ende − Kündigungsfrist ≤ heute</c>: dann muss der Betrieb entscheiden
/// (kündigen oder verlängern lassen). Der tägliche Job sammelt je Org die betroffenen Verträge, schickt
/// EINE interne Übersicht an die Org-Adresse und merkt sich pro Vertrag, dass erinnert wurde
/// (<see cref="ServiceContract.RenewalRemindedOn"/>) — so wird nicht täglich wiederholt. Ohne
/// hinterlegte Org-Adresse werden die Verträge trotzdem als „erinnert" markiert (kein Dauerstau), aber
/// keine Mail versendet. Alles im Tenant-Scope (RLS).
/// </summary>
public sealed class ContractReminderService(
    WmDbContext ctx, ITenantContext tenant, IInternalMailSender mail, ILogger<ContractReminderService> logger)
{
    // v2-Fund V2-8: Früher lief ALLES — auch mail.SendAsync — in EINER Transaktion. Das hielt die
    // Tenant-Tx (und Zeilensperren auf den Verträgen) über den ganzen SMTP-Roundtrip offen und, schlimmer,
    // ein Commit-Fehler NACH erfolgreichem Versand rollte die „erinnert"-Markierung zurück ⇒ nächster
    // Lauf schickt dieselbe Mail erneut. Jetzt in drei Schritten (wie InvoiceReminderService): lesen (Tx),
    // senden (OHNE Tx), markieren (zweite kurze Tx). Der Versand ist damit at-least-once entkoppelt.
    public async Task<ContractReminderRunSummary> RunDueAsync(DateOnly today, CancellationToken ct = default)
    {
        // 1. Lesen: fällige Verträge + Org-Adresse + Kundennamen — alles in EINER Tx, ohne Versand.
        var gelesen = await ctx.InTxAsync(async () =>
        {
            // Grobfilter in SQL (indexnutzbar über ix_service_contract_expiry): die Kündigungsfrist ist
            // auf 0..365 Tage begrenzt, also gilt „Ende − Frist ≤ heute" nur, wenn „Ende ≤ heute + 365".
            // Die exakte, zeilenabhängige Prüfung folgt clientseitig auf der kleinen Kandidatenmenge.
            var maxWindow = today.AddDays(365);
            var candidates = await ctx.ServiceContracts.AsNoTracking()
                .Where(c => c.Status == ContractStatus.Active && c.RenewalRemindedOn == null
                    && c.EndOn != null && c.EndOn <= maxWindow)
                .ToListAsync(ct);
            var due = candidates.Where(c => c.EndOn!.Value.AddDays(-c.NoticePeriodDays) <= today).ToList();
            if (due.Count == 0) return (Due: due, Email: (string?)null, OrgName: "", Names: null!);

            var org = await ctx.Organizations.AsNoTracking()
                .Where(o => o.Id == tenant.RequiredOrganizationId)
                .Select(o => new { o.Name, o.Email }).SingleAsync(ct);
            var custIds = due.Select(c => c.CustomerId).Distinct().ToList();
            var names = await ctx.Customers.AsNoTracking()
                .Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.DisplayName, ct);
            return (Due: due, Email: org.Email, OrgName: org.Name, Names: (IReadOnlyDictionary<Guid, string>)names);
        }, ct);

        var due = gelesen.Due;
        if (due.Count == 0) return new ContractReminderRunSummary(0, false);

        // Ohne hinterlegte Org-Adresse kann NICHT versendet werden. Dann die Verträge NICHT als
        // erinnert markieren (Review-Fix F4) — sonst ginge die Erinnerung still verloren und bliebe
        // auch nach späterem Eintragen einer Adresse für immer unterdrückt.
        if (string.IsNullOrWhiteSpace(gelesen.Email))
        {
            logger.LogWarning(
                "Vertrags-Ablauferinnerung: {Count} Vertrag/Verträge in der Kündigungsfrist, aber keine "
                + "Org-Adresse hinterlegt — nichts versendet, wird beim nächsten Lauf erneut versucht.",
                due.Count);
            return new ContractReminderRunSummary(due.Count, false);
        }

        // 2. Senden AUSSERHALB jeder Transaktion — keine offene Tenant-Tx über den SMTP-Roundtrip.
        var body = BuildBody(due, gelesen.Names, gelesen.OrgName);
        await mail.SendAsync(gelesen.Email!, $"Wartungsverträge: {due.Count} in der Kündigungsfrist", body, ct);

        // 3. In einer zweiten, kurzen Tx markieren. `RenewalRemindedOn == null` macht es idempotent —
        //    hätte ein paralleler Lauf schon markiert, passiert hier nichts Doppeltes.
        var ids = due.Select(c => c.Id).ToList();
        await ctx.InTxAsync(async () => await ctx.ServiceContracts
            .Where(c => ids.Contains(c.Id) && c.RenewalRemindedOn == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RenewalRemindedOn, today), ct), ct);

        return new ContractReminderRunSummary(due.Count, true);
    }

    private static string BuildBody(
        IReadOnlyList<ServiceContract> due, IReadOnlyDictionary<Guid, string> names, string orgName)
    {
        var sb = new StringBuilder();
        sb.Append("Folgende Wartungsverträge laufen in ihre Kündigungsfrist. Bitte prüfen, ob gekündigt oder ")
          .Append("verlängert werden soll:\n\n");
        foreach (var c in due.OrderBy(c => c.EndOn))
        {
            var kunde = names.GetValueOrDefault(c.CustomerId, "—");
            var nr = c.Number is { } n ? $"Nr. {n}" : "(Entwurf)";
            var art = c.AutoRenew
                ? "verlängert sich automatisch, wenn nicht gekündigt"
                : "läuft aus, wenn nicht verlängert";
            sb.Append($"• {nr} — {kunde} — {c.Title}: Ende {c.EndOn:dd.MM.yyyy} ")
              .Append($"(Kündigungsfrist {c.NoticePeriodDays} Tage; {art})\n");
        }
        sb.Append($"\n— {orgName}, Wartungsmanager");
        return sb.ToString();
    }
}
