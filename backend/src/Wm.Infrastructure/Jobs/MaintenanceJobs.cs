using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wm.Domain.Maintenance.Application;
using Wm.Domain.Messaging.Application;
using Wm.Infrastructure.Repositories;
using Wm.Infrastructure.Tenancy;

namespace Wm.Infrastructure.Jobs;

/// <summary>
/// B7 — Die wiederkehrenden Jobs. Jeder iteriert ALLE Orgs und führt die Arbeit
/// je Org im Tenant-Scope aus (TenantScopeRunner setzt den RLS-GUC pro Iteration).
/// Ein Fehler in einer Org bricht die anderen NICHT ab (isoliert, geloggt) —
/// ein defekter Mandant darf nicht den ganzen nächtlichen Lauf killen.
/// Hangfire hängt nur den Cron an diese Methoden; die Logik ist framework-frei
/// testbar.
/// </summary>
public sealed class MaintenanceJobs(
    OrgEnumerator orgs, TenantScopeRunner runner, ILogger<MaintenanceJobs> logger)
{
    /// <summary>Nächtlich: fehlende Aufgaben für alle aktiven Pläne erzeugen.</summary>
    public Task GenerateAllAsync(CancellationToken ct = default)
        => ForEachOrg("GenerateForPlan", async sp =>
        {
            var plans = sp.GetRequiredService<PlanRepository>();
            var service = sp.GetRequiredService<MaintenancePlanService>();
            int erzeugt = 0, gescheitert = 0;
            foreach (var planId in await plans.ActivePlanIdsAsync(ct))
            {
                // Zweitprüfung Etappe 1 (Z-06) — JEDEN Plan einzeln absichern. Vorher stoppte ein
                // einziger Fehler (typisch: der Plan verschwindet zwischen Aufzählung und Zugriff ⇒
                // PlanNotFoundException) die Erzeugung für ALLE FOLGENDEN Pläne dieser Org. Bei einem
                // dauerhaft scheiternden Plan entstanden für den ganzen Betrieb NIE WIEDER
                // Wartungsaufgaben — jede Nacht neu, sichtbar nur als eine Zeile im Containerlog.
                // Bei gesetzlich vorgeschriebenen Wartungen ist das der teuerste stille Ausfall im
                // System. ForEachOrg macht die Isolation je Org längst vorbildlich; hier fehlte sie.
                try
                {
                    erzeugt += await service.GenerateForPlanAsync(planId, ct: ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    gescheitert++;
                    logger.LogError(ex,
                        "GenerateForPlan: Wartungsplan {PlanId} fehlgeschlagen — übersprungen.", planId);
                }
            }
            if (gescheitert > 0)
                logger.LogWarning("GenerateForPlan: {Erzeugt} Aufgabe(n) erzeugt, {Gescheitert} Plan/Pläne fehlgeschlagen.",
                    erzeugt, gescheitert);
        }, ct);

    /// <summary>Nächtlich, REIHENFOLGE: erst planen (queued), dann senden.</summary>
    public Task RunRemindersAsync(CancellationToken ct = default)
        => ForEachOrg("Reminder", async sp =>
        {
            await sp.GetRequiredService<ReminderPlanningService>().PlanAsync(ct);
            var report = await sp.GetRequiredService<ReminderSendService>().SendAsync(ct);
            // Z-05: Fehlschläge sichtbar machen. Der Sendedienst isoliert jetzt pro Erinnerung
            // (eine kaputte Adresse blockiert nicht mehr alle dahinter) — dann darf die Zahl aber
            // nicht in der Rückgabe versanden.
            if (report.Failed > 0)
                logger.LogWarning("Reminder: {Sent} gesendet, {Failed} fehlgeschlagen (bleiben in der Warteschlange).",
                    report.Sent + report.Redirected, report.Failed);
        }, ct);

    /// <summary>Montags früh: interner Wochen-Digest.</summary>
    /// <summary>ADR-0076 P3: fällige Wartungsvertrags-Rechnungen je Org erzeugen (täglich).</summary>
    public Task RunContractBillingAsync(CancellationToken ct = default)
        => ForEachOrg("ContractBilling", async sp =>
        {
            var today = Wm.Infrastructure.Common.WmTime.Today();
            var s = await sp.GetRequiredService<Wm.Infrastructure.Billing.ContractBillingService>().RunDueAsync(today, ct);
            if (s.Due > 0)
                logger.LogInformation("ContractBilling: {Due} fällig, {Invoiced} Rechnung(en) erzeugt.", s.Due, s.Invoiced);
        }, ct);

    /// <summary>ADR-0076 P9: Ablauf-/Kündigungs-Erinnerung je Org (täglich).</summary>
    public Task RunContractExpiryRemindersAsync(CancellationToken ct = default)
        => ForEachOrg("ContractExpiryReminders", async sp =>
        {
            var today = Wm.Infrastructure.Common.WmTime.Today();
            var s = await sp.GetRequiredService<Wm.Infrastructure.Billing.ContractReminderService>().RunDueAsync(today, ct);
            if (s.Due > 0)
                logger.LogInformation("ContractExpiryReminders: {Due} in Kündigungsfrist, versendet={Mailed}.", s.Due, s.Mailed);
        }, ct);

    /// <summary>
    /// Z-25: Täglich fällige Löschanträge ausführen. Läuft wie alles andere je Org im
    /// Tenant-Scope — die Anonymisierung kann damit niemals einen fremden Betrieb treffen,
    /// selbst wenn die Auswahl fehlerhaft wäre (FORCE ROW LEVEL SECURITY greift auch für
    /// den Tabellen-Eigentümer).
    /// </summary>
    public Task RunDueOrgDeletionsAsync(CancellationToken ct = default)
        => ForEachOrg("OrgDeletion", async sp =>
        {
            var heute = Wm.Infrastructure.Common.WmTime.Today();
            if (await sp.GetRequiredService<Wm.Infrastructure.Auth.OrgDeletionService>()
                    .ExecuteIfDueAsync(heute, ct))
                logger.LogWarning("OrgDeletion: Betrieb anonymisiert (Löschantrag fällig).");
        }, ct);

    public Task RunWeeklyDigestAsync(CancellationToken ct = default)
        => ForEachOrg("WeeklyDigest", async sp =>
            await sp.GetRequiredService<WeeklyDigestService>().RunAsync(ct), ct);

    private async Task ForEachOrg(string job, Func<IServiceProvider, Task> work, CancellationToken ct)
    {
        var orgIds = await orgs.AllOrganizationIdsAsync(ct);
        logger.LogInformation("Job {Job}: starte für {Count} Organisation(en).", job, orgIds.Count);
        int ok = 0, failed = 0;
        foreach (var orgId in orgIds)
        {
            try
            {
                await runner.RunAsTenant(orgId, work);
                ok++;
            }
            catch (Exception ex)
            {
                failed++;
                logger.LogError(ex, "Job {Job} für Org {OrgId} fehlgeschlagen — übersprungen.", job, orgId);
            }
        }
        logger.LogInformation("Job {Job}: {Ok} ok, {Failed} fehlgeschlagen.", job, ok, failed);
    }
}
