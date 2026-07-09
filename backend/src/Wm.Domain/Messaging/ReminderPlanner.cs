namespace Wm.Domain.Messaging;

/// <summary>
/// AP 6.2 — Erinnerungs-Engine, der defensive Kern als pure Funktionen.
/// Architekturregel aus dem Plan: PLANEN und SENDEN sind zwei getrennte Jobs.
///  * <see cref="ReminderPlanner"/>: ermittelt, welche Notifications angelegt
///    gehören (idempotent prüfbar, bevor irgendetwas rausgeht)
///  * <see cref="SendGate"/>: letzte Instanz vor jedem Batch — Kill-Switches,
///    Batch-Limit, Consent-ZWEITprüfung, Testmodus-Umleitung
/// Das vierte Netz (Unique-Index) liegt in db/migrations/005_notifications.sql.
/// </summary>
public static class ReminderPlanner
{
    public const string TemplateCustomerReminder = "customer_reminder";

    public sealed record OrgReminderSettings(
        Guid OrganizationId,
        bool ExternalRemindersEnabled,
        bool TestMode,                 // Standard bei neuen Orgs: AN (DB-Default)
        string OrgEmail,               // Umleitungsziel im Testmodus
        int LeadDays);                 // "X Tage vor Fälligkeitsfenster"

    /// <summary>Aufgabe inkl. der fürs Erinnern nötigen Kundendaten (vom Service geladen).</summary>
    public sealed record ReminderCandidate(
        Guid TaskId, DateOnly DueFrom, Guid CustomerId,
        string? CustomerEmail, bool CustomerEmailConsent);

    /// <summary>Bereits existierende Notification (Dedup-Schlüssel wie DB-Index).</summary>
    public sealed record ExistingNotification(string Template, Guid? TaskId, Guid? CustomerId);

    public sealed record PlannedNotification(
        string Template, Guid TaskId, Guid CustomerId, string RecipientEmail);

    /// <summary>
    /// Regel: Erinnerung genau dann, wenn heute im Fenster
    /// [DueFrom − LeadDays, DueFrom) liegt, Org-Einstellung aktiv ist UND
    /// Kunden-Consent vorliegt. Consent wird hier UND im SendGate geprüft
    /// (Kunde kann zwischen Planen und Senden widerrufen — Stolperfalle im Plan).
    /// Zeitbasis: <paramref name="todayUtc"/> = UTC-Mitternacht (dokumentierte Konvention).
    /// </summary>
    public static IReadOnlyList<PlannedNotification> PlanCustomerReminders(
        OrgReminderSettings settings,
        IReadOnlyCollection<ReminderCandidate> candidates,
        IReadOnlyCollection<ExistingNotification> existing,
        DateOnly todayUtc)
    {
        if (!settings.ExternalRemindersEnabled) return [];

        var alreadyPlanned = existing
            .Where(e => e.Template == TemplateCustomerReminder)
            .Select(e => (e.TaskId, e.CustomerId))
            .ToHashSet();

        var result = new List<PlannedNotification>();
        foreach (var c in candidates)
        {
            if (!c.CustomerEmailConsent || string.IsNullOrWhiteSpace(c.CustomerEmail)) continue;

            var windowStart = c.DueFrom.AddDays(-settings.LeadDays);
            bool inWindow = todayUtc >= windowStart && todayUtc < c.DueFrom;
            if (!inWindow) continue;

            // Dedup fachlich (Schicht 1); Schicht 2 = Unique-Index in der DB
            if (alreadyPlanned.Contains((c.TaskId, c.CustomerId))) continue;

            alreadyPlanned.Add((c.TaskId, c.CustomerId));   // Review-Befund 2: Dedup
                // auch INNERHALB eines Laufs — doppelte Kandidaten (z. B. durch
                // fehlerhaften Join im Service) dürfen keine Doppel-Mail planen.
            result.Add(new PlannedNotification(
                TemplateCustomerReminder, c.TaskId, c.CustomerId, c.CustomerEmail!));
        }
        return result;
    }
}

public static class SendGate
{
    public enum Verdict { Send, RedirectTestMode, Blocked }

    public sealed record GateResult(Verdict Verdict, string RecipientEmail, string? BlockReason)
    {
        public static GateResult Blocked_(string reason) => new(Verdict.Blocked, "", reason);
    }

    /// <summary>
    /// Letzte Prüfung unmittelbar vor dem Versand EINER externen Mail.
    /// Reihenfolge bewusst: globaler Kill-Switch schlägt alles.
    /// </summary>
    public static GateResult Evaluate(
        bool globalExternalSendPaused,          // globaler Config-Schalter (AP 6.2 Nr. 3)
        ReminderPlanner.OrgReminderSettings settings,
        bool customerConsentStillValid,         // ZWEITprüfung beim Senden
        string customerEmail,
        int sentTodayForOrg,
        int dailyBatchLimitPerOrg = 200)        // Safety-Limit (AP 6.2 Nr. 4)
    {
        if (globalExternalSendPaused)
            return GateResult.Blocked_("Globaler Kill-Switch: externer Versand pausiert.");
        if (!settings.ExternalRemindersEnabled)
            return GateResult.Blocked_("Org hat externe Erinnerungen deaktiviert.");
        if (!customerConsentStillValid)
            return GateResult.Blocked_("Kunden-Consent liegt nicht (mehr) vor.");
        if (sentTodayForOrg >= dailyBatchLimitPerOrg)
            return GateResult.Blocked_(
                $"Batch-Limit erreicht ({dailyBatchLimitPerOrg}/Tag) — Alarm an Betreiber, " +
                "möglicher Logikfehler (Schutz vor Massen-Fehlversand).");

        // Testmodus (AP 6.2 Nr. 5): Umleitung an Betriebsadresse, Betreff bekommt
        // im Template den Banner "TESTMODUS" — der Betrieb schaltet bewusst scharf.
        return settings.TestMode
            ? new GateResult(Verdict.RedirectTestMode, settings.OrgEmail, null)
            : new GateResult(Verdict.Send, customerEmail, null);
    }
}
