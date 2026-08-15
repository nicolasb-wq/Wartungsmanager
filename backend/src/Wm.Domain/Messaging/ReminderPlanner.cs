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

    /// <summary>Template-Name EINER Staffel-Stufe (ADR-0048), z. B. „customer_reminder:7".
    /// Der Dedup-Index trägt den Template-Namen ⇒ je Stufe genau EINE Mail je Aufgabe.</summary>
    public static string ReminderTemplate(int leadDays) => $"{TemplateCustomerReminder}:{leadDays}";

    /// <summary>Liest den Vorlauf aus einem Staffel-Template zurück (null, wenn keiner).</summary>
    public static int? LeadDaysOf(string template) =>
        template.StartsWith(TemplateCustomerReminder + ":", StringComparison.Ordinal)
        && int.TryParse(template.AsSpan(TemplateCustomerReminder.Length + 1), out var n) ? n : null;

    public sealed record OrgReminderSettings(
        Guid OrganizationId,
        bool ExternalRemindersEnabled,
        bool TestMode,                 // Standard bei neuen Orgs: AN (DB-Default)
        string OrgEmail,               // Umleitungsziel im Testmodus
        IReadOnlyList<int> LeadDaysList);   // Staffel-Vorläufe, je Wert eine Mail (ADR-0048)

    /// <summary>Aufgabe inkl. der fürs Erinnern nötigen Kundendaten (vom Service geladen).</summary>
    public sealed record ReminderCandidate(
        Guid TaskId, DateOnly DueFrom, Guid CustomerId,
        string? CustomerEmail, bool CustomerEmailConsent);

    /// <summary>Bereits existierende Notification (Dedup-Schlüssel wie DB-Index).</summary>
    public sealed record ExistingNotification(string Template, Guid? TaskId, Guid? CustomerId);

    public sealed record PlannedNotification(
        string Template, Guid TaskId, Guid CustomerId, string RecipientEmail);

    /// <summary>
    /// Staffel-Regel (ADR-0048): je konfigurierter Vorlauf-Stufe N eine Mail. Die Stufen
    /// (absteigend sortiert) teilen sich [DueFrom−N, DueFrom) in ANEINANDER GRENZENDE
    /// Fenster auf: Stufe N feuert, wenn heute in [DueFrom−N, DueFrom−N_next) liegt
    /// (N_next = nächstkleinerer Vorlauf, letzte Stufe endet bei DueFrom). Dadurch geht
    /// PRO Lauf höchstens EINE Stufe je Aufgabe raus (keine Bündelung), und verpasste
    /// Tage werden nachgeholt. Je Stufe ein eigener Template-Name ⇒ eigener Dedup-Eintrag.
    /// Consent wird hier UND im SendGate geprüft (Widerruf zwischen Planen und Senden).
    /// Zeitbasis: <paramref name="today"/> ist der Europe/Berlin-Kalendertag (WmZone/WmTime,
    /// P-01) — NICHT der UTC-Tag. Die Fälligkeiten (DueFrom) sind ebenfalls Berliner Kalendertage,
    /// beide Maßstäbe müssen übereinstimmen (sonst rutschte ein Fenster um einen Tag).
    /// </summary>
    public static IReadOnlyList<PlannedNotification> PlanCustomerReminders(
        OrgReminderSettings settings,
        IReadOnlyCollection<ReminderCandidate> candidates,
        IReadOnlyCollection<ExistingNotification> existing,
        DateOnly today)
    {
        if (!settings.ExternalRemindersEnabled) return [];

        // Stufen absteigend + eindeutig (7,2,1). Fenster-Untergrenze der Folge-Stufe.
        var leads = settings.LeadDaysList.Where(n => n >= 1).Distinct()
            .OrderByDescending(n => n).ToArray();
        if (leads.Length == 0) return [];

        // Dedup-Schlüssel enthält jetzt den Template-Namen (je Stufe eigener) — Schicht 1;
        // Schicht 2 = Unique-Index (template, task, customer) in der DB.
        var alreadyPlanned = existing
            .Select(e => (e.Template, e.TaskId, e.CustomerId))
            .ToHashSet();

        var result = new List<PlannedNotification>();
        foreach (var c in candidates)
        {
            if (!c.CustomerEmailConsent || string.IsNullOrWhiteSpace(c.CustomerEmail)) continue;

            for (int i = 0; i < leads.Length; i++)
            {
                var windowStart = c.DueFrom.AddDays(-leads[i]);
                var windowEnd = c.DueFrom.AddDays(-(i + 1 < leads.Length ? leads[i + 1] : 0));
                if (today < windowStart || today >= windowEnd) continue;

                var template = ReminderTemplate(leads[i]);
                var key = (template, (Guid?)c.TaskId, (Guid?)c.CustomerId);
                if (alreadyPlanned.Contains(key)) break;   // Stufe schon geplant/gesendet
                alreadyPlanned.Add(key);                    // Dedup auch INNERHALB des Laufs
                result.Add(new PlannedNotification(template, c.TaskId, c.CustomerId, c.CustomerEmail!));
                break;   // höchstens EINE Stufe je Aufgabe pro Lauf
            }
        }
        return result;
    }
}

public static class SendGate
{
    // Blocked = TERMINAL (Consent weg, Org aus, Kill-Switch): die Notification wird als
    // 'blocked' festgeschrieben und nie wieder versucht. Deferred = TRANSIENT: nur das
    // Tageslimit ist erreicht; die Notification bleibt 'queued' und geht in einem der
    // Folgeläufe raus (das Limit ist ein Tages-Throttle, kein endgültiges Nein). Diese
    // Trennung verhindert, dass die Erinnerungen 201..N einer großen Nacht dauerhaft
    // verloren gehen (Prüfbefund: 'blocked' ist terminal, und der Planer legt sie wegen
    // des Dedup-Schlüssels nie neu an).
    public enum Verdict { Send, RedirectTestMode, Blocked, Deferred }

    public sealed record GateResult(Verdict Verdict, string RecipientEmail, string? BlockReason)
    {
        public static GateResult Blocked_(string reason) => new(Verdict.Blocked, "", reason);
        public static GateResult Deferred_(string reason) => new(Verdict.Deferred, "", reason);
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
            // TRANSIENT (nicht terminal): Tageslimit erreicht ⇒ auf einen Folgelauf verschieben,
            // NICHT als 'blocked' festschreiben. Das Limit schützt vor Massen-Fehlversand, ist
            // aber ein Tages-Deckel — würde man hier terminal blockieren, gingen alle Erinnerungen
            // jenseits des Limits unwiederbringlich verloren (Dedup verhindert Neuplanung).
            return GateResult.Deferred_(
                $"Tageslimit erreicht ({dailyBatchLimitPerOrg}/Tag) — Rest wird auf den nächsten " +
                "Lauf verschoben (Schutz vor Massen-Fehlversand).");

        // Testmodus (AP 6.2 Nr. 5): Umleitung an Betriebsadresse, Betreff bekommt
        // im Template den Banner "TESTMODUS" — der Betrieb schaltet bewusst scharf.
        return settings.TestMode
            ? new GateResult(Verdict.RedirectTestMode, settings.OrgEmail, null)
            : new GateResult(Verdict.Send, customerEmail, null);
    }
}
