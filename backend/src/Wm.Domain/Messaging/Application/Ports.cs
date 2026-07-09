using Wm.Domain.Maintenance;

namespace Wm.Domain.Messaging.Application;

/// <summary>
/// Ports der Messaging-Schicht (Clean Architecture, framework-frei). RLS-Vertrag
/// wie bei Maintenance: alle Aufrufe laufen im Tenant-Scope; für den nächtlichen
/// Job iteriert der Adapter die Orgs und ruft je Org im eigenen Scope auf.
/// </summary>
public interface IReminderDataPort
{
    /// <summary>Org-Einstellungen (Testmodus, Vorlauf, aktiviert) der aktuellen Org.</summary>
    Task<ReminderPlanner.OrgReminderSettings> GetSettingsAsync(CancellationToken ct = default);

    /// <summary>Offene Aufgaben mit Kundendaten, deren Fälligkeit ins Vorlauf-Fenster fallen könnte.</summary>
    Task<IReadOnlyList<ReminderPlanner.ReminderCandidate>> GetCandidatesAsync(CancellationToken ct = default);

    /// <summary>Bereits existierende Notifications (Dedup-Abgleich = DB-Unique-Index-Spiegel).</summary>
    Task<IReadOnlyList<ReminderPlanner.ExistingNotification>> GetExistingAsync(CancellationToken ct = default);

    /// <summary>
    /// Legt eine Notification als 'queued' an. MUSS den Unique-Index
    /// ux_notification_dedup respektieren (Konflikt = nicht einfügen, false zurück) —
    /// zweites Dedup-Netz. Rückgabe: true, wenn tatsächlich eingefügt.
    /// </summary>
    Task<bool> EnqueueAsync(ReminderPlanner.PlannedNotification n, CancellationToken ct = default);
}

public interface ISendDataPort
{
    /// <summary>Globaler Kill-Switch (systemweite Config, org-übergreifend).</summary>
    Task<bool> IsGlobalSendPausedAsync(CancellationToken ct = default);
    Task<ReminderPlanner.OrgReminderSettings> GetSettingsAsync(CancellationToken ct = default);

    /// <summary>Alle 'queued' externen Notifications der aktuellen Org.</summary>
    Task<IReadOnlyList<QueuedNotification>> GetQueuedExternalAsync(CancellationToken ct = default);

    /// <summary>Wie viele externe Mails wurden HEUTE für diese Org schon gesendet (Batch-Limit).</summary>
    Task<int> CountSentTodayAsync(CancellationToken ct = default);

    /// <summary>Prüft, ob der Kunde AKTUELL noch Consent hat (Zweitprüfung, Widerruf möglich).</summary>
    Task<bool> HasValidConsentAsync(Guid customerId, CancellationToken ct = default);

    Task MarkSentAsync(Guid notificationId, string recipientEmail, CancellationToken ct = default);
    Task MarkBlockedAsync(Guid notificationId, string reason, CancellationToken ct = default);
}

public sealed record QueuedNotification(
    Guid Id, string Template, Guid? CustomerId, string RecipientEmail);

/// <summary>Tatsächlicher Mailversand (SMTP/API). In Tests ein Fake, der nur zählt.</summary>
public interface IEmailSender
{
    Task SendAsync(string toEmail, string template, bool testModeBanner, CancellationToken ct = default);
}
