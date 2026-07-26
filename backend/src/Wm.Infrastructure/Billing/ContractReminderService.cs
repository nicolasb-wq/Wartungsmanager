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
    public Task<ContractReminderRunSummary> RunDueAsync(DateOnly today, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Aktive Verträge mit Ende, noch nicht erinnert, deren Kündigungsfrist begonnen hat.
            // Grobfilter in SQL (indexnutzbar über ix_service_contract_expiry): die Kündigungsfrist ist
            // auf 0..365 Tage begrenzt, also gilt „Ende − Frist ≤ heute" nur, wenn „Ende ≤ heute + 365".
            // Die exakte, zeilenabhängige Prüfung folgt clientseitig auf der kleinen Kandidatenmenge.
            var maxWindow = today.AddDays(365);
            var candidates = await ctx.ServiceContracts
                .Where(c => c.Status == ContractStatus.Active && c.RenewalRemindedOn == null
                    && c.EndOn != null && c.EndOn <= maxWindow)
                .ToListAsync(ct);
            var due = candidates.Where(c => c.EndOn!.Value.AddDays(-c.NoticePeriodDays) <= today).ToList();
            if (due.Count == 0) return new ContractReminderRunSummary(0, false);

            var org = await ctx.Organizations.AsNoTracking()
                .Where(o => o.Id == tenant.RequiredOrganizationId)
                .Select(o => new { o.Name, o.Email }).SingleAsync(ct);

            // Kundennamen für die Übersicht.
            var custIds = due.Select(c => c.CustomerId).Distinct().ToList();
            var names = await ctx.Customers.AsNoTracking()
                .Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.DisplayName, ct);

            // Ohne hinterlegte Org-Adresse kann NICHT versendet werden. Dann die Verträge NICHT als
            // erinnert markieren (Review-Fix F4) — sonst ginge die Erinnerung still verloren und bliebe
            // auch nach späterem Eintragen einer Adresse für immer unterdrückt. Stattdessen warnen und
            // beim nächsten Lauf erneut versuchen.
            if (string.IsNullOrWhiteSpace(org.Email))
            {
                logger.LogWarning(
                    "Vertrags-Ablauferinnerung: {Count} Vertrag/Verträge in der Kündigungsfrist, aber keine "
                    + "Org-Adresse hinterlegt — nichts versendet, wird beim nächsten Lauf erneut versucht.",
                    due.Count);
                return new ContractReminderRunSummary(due.Count, false);
            }

            var body = BuildBody(due, names, org.Name);
            await mail.SendAsync(org.Email!, $"Wartungsverträge: {due.Count} in der Kündigungsfrist", body, ct);
            foreach (var c in due) c.RenewalRemindedOn = today;   // nur markieren, wenn wirklich versendet
            await ctx.SaveChangesAsync(ct);
            return new ContractReminderRunSummary(due.Count, true);
        }, ct);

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
