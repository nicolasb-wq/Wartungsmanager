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

    /// <summary>
    /// WIEDERANLAUF (Migration 063): holt Notifications zurück, die länger als
    /// <paramref name="olderThan"/> in 'sending' festhängen — Kennzeichen eines Laufs, der
    /// zwischen Beanspruchung und Bestätigung abgestürzt ist (Deploy, Neustart, OOM). Sie gehen
    /// auf 'queued' zurück und werden im selben Lauf zugestellt. OHNE diesen Schritt wären sie
    /// dauerhaft verloren: die Sende-Abfrage zieht nur 'queued', und der Planer legt sie wegen
    /// des statusunabhängigen Dedup-Index nie neu an. Die Frist muss deutlich über jedem
    /// legitimen SMTP-Roundtrip liegen, damit ein PARALLEL laufender Versand nicht gestört wird.
    /// Rückgabe: Anzahl zurückgeholter Zeilen (für Protokollierung).
    /// </summary>
    Task<int> ReclaimStaleSendingAsync(TimeSpan olderThan, CancellationToken ct = default);

    /// <summary>
    /// Phase 1 des zweiphasigen Versands: beansprucht die Notification exklusiv, indem sie
    /// von 'queued' auf 'sending' gesetzt wird — NUR wenn sie noch 'queued' ist. true, wenn
    /// dieser Lauf sie beansprucht hat; false, wenn ein paralleler Lauf schneller war (dann
    /// überspringen, nicht doppelt senden). Der 'sending'-Zwischenstand trennt „Versand läuft"
    /// von „noch offen", damit ein Fehler NACH dem Versand (Bestätigung scheitert) nicht zu
    /// einer zweiten Mail führt.
    /// </summary>
    Task<bool> ClaimForSendAsync(Guid notificationId, CancellationToken ct = default);

    /// <summary>Rollback von <see cref="ClaimForSendAsync"/>: setzt 'sending' zurück auf 'queued'
    /// (nur wenn noch 'sending'). Aufruf NUR, wenn der Versand FEHLSCHLUG (die Mail also NICHT
    /// rausging) — so wird im nächsten Lauf erneut versucht, ohne Verlust und ohne Dublette.</summary>
    Task RequeueAsync(Guid notificationId, CancellationToken ct = default);

    /// <summary>Phase 3: bestätigt den erfolgreichen Versand ('sending'/'queued' → 'sent').</summary>
    Task MarkSentAsync(Guid notificationId, string recipientEmail, CancellationToken ct = default);
    Task MarkBlockedAsync(Guid notificationId, string reason, CancellationToken ct = default);
}

public sealed record QueuedNotification(
    Guid Id, string Template, Guid? CustomerId, string RecipientEmail, Guid? RelatedTaskId);

/// <summary>Tatsächlicher Mailversand (SMTP/API). In Tests ein Fake, der nur zählt.</summary>
public interface IEmailSender
{
    /// <summary>
    /// ADR-0049 (②b): <paramref name="relatedTaskId"/> ist die Aufgabe hinter einer
    /// Kunden-Erinnerung — der Sender baut daraus den login-losen Verschiebe-Link.
    /// null bei Mails ohne Aufgabenbezug (dann kein Link).
    /// </summary>
    Task SendAsync(string toEmail, string template, bool testModeBanner,
        Guid? relatedTaskId, CancellationToken ct = default);
}

/// <summary>
/// AP 6.2 Nr. 6 — Datenport für den internen Wochen-Digest (montags an Büro/Admin).
/// Der Digest ist INTERN: kein Kunden-Consent, kein globaler Kill-Switch, keine
/// Testmodus-Umleitung — er geht immer an die hinterlegte Org-Adresse. Deshalb
/// ein eigener, schlanker Port statt Mitnutzung von ISendDataPort.
/// RLS-Vertrag wie sonst: der Job iteriert Orgs, ruft je Org im eigenen Scope auf.
/// </summary>
public interface IWeeklyDigestDataPort
{
    /// <summary>Empfänger-Kontext der aktuellen Org (Anzeigename + interne Zieladresse).</summary>
    Task<DigestRecipient?> GetRecipientAsync(CancellationToken ct = default);

    /// <summary>
    /// Alle für die Zählregeln relevanten Aufgaben der aktuellen Org. Der Adapter
    /// darf grob vorfiltern (z. B. terminale Alt-Aufgaben weglassen), MUSS aber
    /// alles liefern, was WeeklyDigest.Compute braucht — die Zählregeln bleiben
    /// bewusst zentral im Domänencode, nicht im SQL.
    /// </summary>
    Task<IReadOnlyList<WeeklyDigest.TaskInfo>> GetTasksAsync(CancellationToken ct = default);

    /// <summary>
    /// Anzahl soft-gelöschter Kunden der aktuellen Org, deren Löschung länger als die
    /// Aufbewahrungsfrist zurückliegt und die noch PII tragen (ADR-0035/0041). Der
    /// Adapter berechnet den Stichtag aus <paramref name="retentionYears"/> — dieselbe
    /// Regel wie der Retention-Bericht, damit Digest und Bericht nicht divergieren.
    /// </summary>
    Task<int> GetRetentionDueCountAsync(int retentionYears, CancellationToken ct = default);
}

/// <summary>Interner Digest-Empfänger: Org-Name fürs Rendering, Mailadresse fürs Ziel.</summary>
public sealed record DigestRecipient(string OrgName, string Email);

/// <summary>Interner Mailversand (Digest). Getrennt von IEmailSender: kein Testmodus-Banner.</summary>
public interface IInternalMailSender
{
    Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default);
}
