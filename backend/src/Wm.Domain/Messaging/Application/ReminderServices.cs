using Wm.Domain.Maintenance.Application;   // IClock

namespace Wm.Domain.Messaging.Application;

/// <summary>
/// AP 6.2 — PLANUNGS-Job (nächtlich, je Org). Trennung von Senden ist Absicht:
/// dieser Job ist idempotent prüfbar, BEVOR irgendetwas rausgeht. Er versendet
/// NICHTS, er legt nur 'queued'-Journaleinträge an.
/// </summary>
public sealed class ReminderPlanningService(IReminderDataPort data, IClock clock)
{
    /// <summary>Rückgabe: Anzahl tatsächlich neu eingereihter Erinnerungen.</summary>
    public async Task<int> PlanAsync(CancellationToken ct = default)
    {
        var settings = await data.GetSettingsAsync(ct);
        if (!settings.ExternalRemindersEnabled) return 0;

        var candidates = await data.GetCandidatesAsync(ct);
        var existing = await data.GetExistingAsync(ct);

        var planned = ReminderPlanner.PlanCustomerReminders(settings, candidates, existing, clock.Today);

        int enqueued = 0;
        foreach (var n in planned)
            if (await data.EnqueueAsync(n, ct))   // Port respektiert Unique-Index
                enqueued++;
        return enqueued;
    }
}

/// <summary>
/// AP 6.2 — SENDE-Job (nächtlich, je Org, NACH dem Planungsjob). Jede Mail
/// durchläuft einzeln das SendGate: globaler Kill-Switch, Org-Schalter,
/// Consent-Zweitprüfung, Tageslimit, Testmodus-Umleitung. Ergebnis wird im
/// Journal festgeschrieben (sent/blocked).
/// </summary>
public sealed class ReminderSendService(ISendDataPort data, IEmailSender email)
{
    public sealed record SendReport(int Sent, int Redirected, int Blocked)
    {
        public int Total => Sent + Redirected + Blocked;
    }

    public async Task<SendReport> SendAsync(CancellationToken ct = default)
    {
        bool globalPaused = await data.IsGlobalSendPausedAsync(ct);
        var settings = await data.GetSettingsAsync(ct);
        var queued = await data.GetQueuedExternalAsync(ct);

        int sent = 0, redirected = 0, blocked = 0;
        // sentToday wird lokal mitgezählt, damit das Limit INNERHALB des Batches greift
        // (nicht erst beim nächsten DB-Refresh) — sonst könnte ein großer Batch das
        // Tageslimit überschreiten, bevor CountSentToday es widerspiegelt.
        int sentToday = await data.CountSentTodayAsync(ct);

        foreach (var q in queued)
        {
            bool consentValid = q.CustomerId is { } cid
                ? await data.HasValidConsentAsync(cid, ct)
                : false;   // externe Erinnerung ohne Kundenbezug ist nicht sendbar

            var verdict = SendGate.Evaluate(
                globalPaused, settings, consentValid, q.RecipientEmail, sentToday);

            switch (verdict.Verdict)
            {
                case SendGate.Verdict.Send:
                    await email.SendAsync(verdict.RecipientEmail, q.Template, false, ct);
                    await data.MarkSentAsync(q.Id, verdict.RecipientEmail, ct);
                    sentToday++; sent++;
                    break;
                case SendGate.Verdict.RedirectTestMode:
                    await email.SendAsync(verdict.RecipientEmail, q.Template, true, ct);
                    await data.MarkSentAsync(q.Id, verdict.RecipientEmail, ct);
                    sentToday++; redirected++;   // zählt gegen das Limit: Schutz auch im Testmodus
                    break;
                case SendGate.Verdict.Blocked:
                    await data.MarkBlockedAsync(q.Id, verdict.BlockReason ?? "blockiert", ct);
                    blocked++;
                    break;
            }
        }
        return new SendReport(sent, redirected, blocked);
    }
}
