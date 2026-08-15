using Wm.Domain.Crm;                        // RetentionPolicy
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
    public sealed record SendReport(int Sent, int Redirected, int Blocked, int Failed = 0, int Deferred = 0)
    {
        public int Total => Sent + Redirected + Blocked + Failed + Deferred;
    }

    /// <summary>
    /// Zweitprüfung Etappe 1 (Z-05): Nach so vielen aufeinanderfolgenden Transportfehlern gilt der
    /// Mailserver als ausgefallen und der Lauf bricht ab, statt jede weitere Erinnerung einzeln gegen
    /// eine tote Verbindung laufen zu lassen. Ohne diesen Deckel würde ein Totalausfall bei 40
    /// Erinnerungen 40 × SMTP-Timeout dauern — mehrere Minuten für nichts.
    /// </summary>
    private const int MaxConsecutiveFailures = 5;

    /// <summary>
    /// Wiederanlauf-Frist: So lange darf eine Erinnerung höchstens „in Zustellung" (Status
    /// 'sending') stehen, bevor sie als Überrest eines ABGESTÜRZTEN Laufs gilt und zurückgeholt
    /// wird. Deutlich über jedem realen SMTP-Roundtrip (Sekunden bis wenige Minuten), damit ein
    /// parallel laufender Versand niemals gestört wird — und deutlich unter dem täglichen
    /// Job-Abstand, damit ein Absturz noch am selben Tag geheilt wird.
    /// </summary>
    private static readonly TimeSpan StaleSendingTimeout = TimeSpan.FromMinutes(30);

    /// <summary>Bestätigungs-Versuche (Phase 3). Ein einzelner Fehlschlag ist meist eine gerissene
    /// Pool-Verbindung; ein weiterer Versuch bekommt eine frische. Verkleinert das Fenster, in dem
    /// eine zugestellte Mail unbestätigt bleibt (und später vom Wiederanlauf erneut ginge).</summary>
    private const int MarkSentAttempts = 3;

    public async Task<SendReport> SendAsync(CancellationToken ct = default)
    {
        bool globalPaused = await data.IsGlobalSendPausedAsync(ct);
        var settings = await data.GetSettingsAsync(ct);

        // ZUERST hängengebliebene Beanspruchungen zurückholen (Migration 063): Zeilen, die ein
        // abgestürzter Vorlauf auf 'sending' stehen ließ, wären sonst dauerhaft verloren (die
        // Abfrage unten zieht nur 'queued', der Planer legt sie wegen Dedup nie neu an). Läuft
        // VOR GetQueuedExternalAsync, damit die zurückgeholten Erinnerungen HIER mitgesendet werden.
        await data.ReclaimStaleSendingAsync(StaleSendingTimeout, ct);

        var queued = await data.GetQueuedExternalAsync(ct);

        int sent = 0, redirected = 0, blocked = 0, failed = 0, deferred = 0, hintereinander = 0;
        // Von einem PARALLELEN Lauf beanspruchte Erinnerungen: nicht unsere Arbeit, sie erscheinen
        // im Report des anderen Laufs. Sie dürfen deshalb weder als „verschoben" noch als Fehler
        // zählen — sonst wiese ein Lauf mit Nebenläufigkeit erfundene Zahlen aus.
        int fremdBeansprucht = 0;
        // sentToday wird lokal mitgezählt, damit das Limit INNERHALB des Batches greift
        // (nicht erst beim nächsten DB-Refresh) — sonst könnte ein großer Batch das
        // Tageslimit überschreiten, bevor CountSentToday es widerspiegelt.
        int sentToday = await data.CountSentTodayAsync(ct);

        foreach (var q in queued)
        {
            // Zweitprüfung Etappe 1 (Z-05) — JEDE Erinnerung einzeln absichern. Vorher riss eine
            // einzige Ausnahme den ganzen Batch ab, typischerweise EIN abgelehnter Empfänger
            // (Tippfehler in der Kunden-Mail ⇒ RecipientNotAccepted). Folgen: alle dahinter liegenden
            // Erinnerungen blieben „queued" und dieselbe kaputte Adresse blockierte sie JEDE NACHT
            // erneut (Head-of-Line-Blocking, dauerhaft); über /jobs/run-reminders bekam der Admin
            // einen 500 ohne Zähler, obwohl ein Teil real draußen war. Dasselbe Muster wie beim
            // Sammel-Mahnlauf und bei der Vertragsabrechnung, hier bisher nicht angewandt.
            try
            {
                bool consentValid = q.CustomerId is { } cid
                    ? await data.HasValidConsentAsync(cid, ct)
                    : false;   // externe Erinnerung ohne Kundenbezug ist nicht sendbar

                var verdict = SendGate.Evaluate(
                    globalPaused, settings, consentValid, q.RecipientEmail, sentToday);

                // Tageslimit erreicht: die Notification NICHT terminal blockieren, sondern
                // 'queued' lassen. sentToday wächst nur — jede weitere Mail dieses Laufs würde
                // ebenfalls verschoben ⇒ Schleife hier abbrechen und den Rest als „deferred"
                // zählen (drainiert in Folgeläufen, älteste zuerst / FIFO).
                if (verdict.Verdict == SendGate.Verdict.Deferred)
                {
                    deferred = queued.Count - (sent + redirected + blocked + failed + fremdBeansprucht);
                    break;
                }

                if (verdict.Verdict == SendGate.Verdict.Blocked)
                {
                    await data.MarkBlockedAsync(q.Id, verdict.BlockReason ?? "blockiert", ct);
                    blocked++;
                    hintereinander = 0;
                    continue;
                }

                // Versand (echt ODER Testmodus-Umleitung) ZWEIPHASIG — verhindert die Dublette,
                // wenn der Versand glückt, aber die Statusfortschreibung danach scheitert:
                //   Phase 1 claim: 'queued' → 'sending' (exklusiv; verliert das Rennen ein
                //                  paralleler Lauf, überspringen wir — der sendet).
                //   Phase 2 send:  Mail raus. Schlägt er fehl, ging NICHTS raus ⇒ 'sending' →
                //                  'queued' zurück (RequeueAsync) und als Fehler zählen (Retry).
                //   Phase 3 mark:  'sending' → 'sent' (mit Wiederholversuchen). Schlägt es endgültig
                //                  fehl, bleibt die Zeile 'sending' — GetQueued zieht nur 'queued',
                //                  also KEINE zweite Mail. Die Mail ist zugestellt ⇒ als gesendet
                //                  zählen. Der Wiederanlauf oben holt sie erst nach der Frist zurück.
                var testMode = verdict.Verdict == SendGate.Verdict.RedirectTestMode;
                if (!await data.ClaimForSendAsync(q.Id, ct)) { fremdBeansprucht++; hintereinander = 0; continue; }
                try
                {
                    await email.SendAsync(verdict.RecipientEmail, q.Template, testMode, q.RelatedTaskId, ct);
                }
                catch
                {
                    await data.RequeueAsync(q.Id, ct);   // Mail ging NICHT raus ⇒ erneut einreihen
                    throw;                               // als Fehler zählen (äußerer catch)
                }
                sentToday++;   // Mail ist raus ⇒ zählt gegen das Tageslimit (auch Testmodus)
                await BestaetigeVersandAsync(q.Id, verdict.RecipientEmail, ct);
                if (testMode) redirected++; else sent++;
                hintereinander = 0;
            }
            catch (OperationCanceledException) { throw; }   // Abbruch ist Abbruch
            catch (Exception)
            {
                // Die Erinnerung bleibt „queued" und wird beim nächsten Lauf erneut versucht — das ist
                // richtig: der Mahnstand/Versandstand wird erst nach Erfolg fortgeschrieben.
                failed++;
                if (++hintereinander >= MaxConsecutiveFailures) break;
            }
        }
        return new SendReport(sent, redirected, blocked, failed, deferred);
    }

    /// <summary>
    /// Phase 3 des Versands: den ERFOLGTEN Versand bestätigen ('sending' → 'sent'). Die Mail ist zu
    /// diesem Zeitpunkt bereits raus — ein Fehler hier darf den Lauf also NICHT abbrechen und die
    /// Erinnerung NICHT als fehlgeschlagen zählen. Mehrere Versuche, weil der häufigste Fall eine
    /// gerissene Pool-Verbindung ist (der nächste Versuch bekommt eine frische). Bleibt es dabei,
    /// verharrt die Zeile auf 'sending': keine zweite Mail, und der Wiederanlauf des nächsten Laufs
    /// entscheidet nach Ablauf der Frist über eine erneute Zustellung.
    /// </summary>
    private async Task BestaetigeVersandAsync(Guid id, string recipientEmail, CancellationToken ct)
    {
        for (int versuch = 1; ; versuch++)
        {
            try
            {
                await data.MarkSentAsync(id, recipientEmail, ct);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch when (versuch < MarkSentAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
            }
            catch
            {
                return;   // endgültig unbestätigt — bewusst kein Fehler, die Mail IST zugestellt
            }
        }
    }
}

/// <summary>
/// AP 6.2 Nr. 6 — WOCHEN-DIGEST-Job (montags früh, je Org). Rein orchestrierend:
/// lädt die Aufgaben, ruft die zentrale Zähl-/Renderlogik (WeeklyDigest) auf und
/// stellt genau EINE interne Mail zu. Bewusste Regeln:
///  * Kein Empfänger hinterlegt ⇒ nichts tun (kein Fehler — Org ohne Digest-Adresse).
///  * Leerer Digest wird DENNOCH gesendet: die beruhigende "alles im grünen
///    Bereich"-Mail ist Feature, kein Rauschen (Betrieb sieht: Montag, alles ok).
///    Wer das nicht will, deaktiviert den Digest org-seitig (Adapter liefert dann
///    keinen Empfänger). Diese Entscheidung ist hier zentral, nicht im Adapter.
/// Trennung von Senden/Planen wie bei den Reminders ist hier NICHT nötig: der
/// Digest hat keinen Consent/Kill-Switch, kein Fehlversand-Risiko an Kunden.
/// </summary>
public sealed class WeeklyDigestService(
    IWeeklyDigestDataPort data, IInternalMailSender mail, IClock clock, RetentionPolicy retention)
{
    public const string SubjectPrefix = "Ihr Wartungs-Wochenüberblick";

    public sealed record DigestResult(
        bool Sent, WeeklyDigest.Digest Digest, string? SkippedReason,
        string? Subject = null, string? Body = null)
    {
        public static DigestResult Skipped(string reason)
            => new(false, new WeeklyDigest.Digest(0, 0, 0), reason);
    }

    /// <summary>Erstellt und VERSENDET den Wochen-Digest der aktuellen Org.</summary>
    public Task<DigestResult> RunAsync(CancellationToken ct = default)
        => ExecuteAsync(send: true, ct);

    /// <summary>Erstellt den Wochen-Digest, VERSENDET aber NICHT — für die Admin-Vorschau
    /// (ADR-0043): der Betrieb sieht Betreff + Text (inkl. Retention-Zeile), ohne dass
    /// eine Mail rausgeht. Read-only, keine Nebenwirkung.</summary>
    public Task<DigestResult> PreviewAsync(CancellationToken ct = default)
        => ExecuteAsync(send: false, ct);

    private async Task<DigestResult> ExecuteAsync(bool send, CancellationToken ct)
    {
        var recipient = await data.GetRecipientAsync(ct);
        if (recipient is null)
            return DigestResult.Skipped("Keine Digest-Adresse hinterlegt.");
        if (string.IsNullOrWhiteSpace(recipient.Email))
            return DigestResult.Skipped("Digest-Adresse leer.");

        var tasks = await data.GetTasksAsync(ct);
        var retentionDue = await data.GetRetentionDueCountAsync(retention.CustomerYears, ct);
        var digest = WeeklyDigest.Compute(tasks, clock.Today, retentionDue);
        var body = WeeklyDigest.RenderText(digest, recipient.OrgName);

        // Betreff trägt die Kernzahl, damit der Betrieb ohne Öffnen die Lage sieht.
        var subject = digest.HasContent
            ? $"{SubjectPrefix}: {digest.Overdue} überfällig, {digest.DueThisMonth} fällig"
            : $"{SubjectPrefix}: alles im grünen Bereich";

        if (send) await mail.SendAsync(recipient.Email, subject, body, ct);
        return new DigestResult(send, digest, null, subject, body);
    }
}
