using Microsoft.EntityFrameworkCore;
using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Domain.Messaging;
using Wm.Domain.Messaging.Application;
using Wm.Infrastructure.Persistence;
using Wm.Infrastructure.Tenancy;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Adapters;

/// <summary>Produktiv-Uhr: „heute" ist der Europe/Berlin-Kalendertag (WmZone/WmTime, P-01) —
/// NICHT der UTC-Tag. So laufen Reminder-Fenster und -Tageslimit auf demselben Maßstab wie der
/// Rest der Anwendung (Fälligkeiten, Mahnungen, Auswertungen).</summary>
public sealed class SystemClock : IClock
{
    public DateOnly Today => Wm.Infrastructure.Common.WmTime.Today();
    public DateTimeOffset Now => DateTimeOffset.UtcNow;   // Z-5: sekundengenau für Token-Ablauf
}

/// <summary>
/// B4: EF-Adapter für IReminderDataPort (Planungs-Job). Läuft im Tenant-Scope
/// der aktuellen Org (RLS + Query-Filter begrenzen alles Weitere).
/// </summary>
public sealed class ReminderDataEfAdapter(WmDbContext ctx, ITenantContext tenant, IClock clock)
    : IReminderDataPort
{
    public Task<ReminderPlanner.OrgReminderSettings> GetSettingsAsync(CancellationToken ct = default)
        => ctx.InTxAsync(() => LoadSettingsAsync(ctx, tenant, ct), ct);

    /// <summary>Gemeinsame Settings-Projektion für Planungs- UND Sende-Adapter.</summary>
    internal static async Task<ReminderPlanner.OrgReminderSettings> LoadSettingsAsync(
        WmDbContext ctx, ITenantContext tenant, CancellationToken ct)
    {
        var orgId = tenant.RequiredOrganizationId;
        return await ctx.Organizations.AsNoTracking()
            .Where(o => o.Id == orgId)
            .Select(o => new ReminderPlanner.OrgReminderSettings(
                o.Id, o.ExternalRemindersEnabled, o.ExternalMailTestMode,
                o.Email ?? "", o.ReminderLeadDaysList))
            .SingleAsync(ct);
    }

    public Task<IReadOnlyList<ReminderPlanner.ReminderCandidate>> GetCandidatesAsync(
        CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<ReminderPlanner.ReminderCandidate>>(async () =>
        {
            // Grobfilter (Portvertrag erlaubt Vorfilterung, der Planner entscheidet
            // exakt): offene = unterminierte Aufgaben (status=due), Fälligkeit im
            // Fenster (heute, heute+lead]. Kundenkette: Task→Plan→Anlage→Objekt→Kunde.
            // Soft-Delete per WHERE (Vertragspunkt: KEIN zweiter Query-Filter).
            var today = clock.Today;
            // Grobfilter über den WEITESTEN Vorlauf (Max der Staffel); der Planer wählt
            // dann je Aufgabe die genaue Stufe (ADR-0048).
            var leads = (await LoadSettingsAsync(ctx, tenant, ct)).LeadDaysList;
            var lead = leads.Count > 0 ? leads.Max() : 0;
            var horizon = today.AddDays(lead);

            return await (
                from t in ctx.MaintenanceTasks.AsNoTracking()
                join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
                where t.Status == TaskStatus.Due
                      && t.DueFrom > today && t.DueFrom <= horizon
                      && c.DeletedAt == null
                select new ReminderPlanner.ReminderCandidate(
                    t.Id, t.DueFrom, c.Id, c.Email, c.EmailConsent)
            ).ToListAsync(ct);
        }, ct);

    public Task<IReadOnlyList<ReminderPlanner.ExistingNotification>> GetExistingAsync(
        CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<ReminderPlanner.ExistingNotification>>(async () =>
            await ctx.Notifications.AsNoTracking()
                .Where(n => n.IsExternal && n.RelatedTaskId != null && n.RecipientCustomerId != null)
                .Select(n => new ReminderPlanner.ExistingNotification(
                    n.Template, n.RelatedTaskId, n.RecipientCustomerId))
                .ToListAsync(ct), ct);

    public Task<bool> EnqueueAsync(
        ReminderPlanner.PlannedNotification n, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // ON CONFLICT DO NOTHING gegen ux_notification_dedup — zweites
            // Dedup-Netz laut Portvertrag (Konflikt = false, kein Fehler).
            var org = tenant.RequiredOrganizationId;
            var inserted = await ctx.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO notification
                    (organization_id, template, related_task_id, recipient_customer_id,
                     recipient_email, is_external, status)
                VALUES ({org}, {n.Template}, {n.TaskId}, {n.CustomerId},
                        {n.RecipientEmail}, true, 'queued')
                ON CONFLICT DO NOTHING
                """, ct);
            return inserted > 0;
        }, ct);
}

/// <summary>
/// B4: EF-Adapter für ISendDataPort (Sende-Job, SendGate-Datenbasis).
/// </summary>
public sealed class SendDataEfAdapter(WmDbContext ctx, ITenantContext tenant, IClock clock)
    : ISendDataPort
{
    public Task<bool> IsGlobalSendPausedAsync(CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // app_config ist systemweit (kein RLS, wm_app nur SELECT — Migration 010).
            // Fail-closed: fehlt der Schlüssel oder ist der Wert nicht exakt 'false',
            // gilt der Versand als pausiert.
            var value = await ctx.Database
                .SqlQuery<string>($"SELECT value AS \"Value\" FROM app_config WHERE key = 'external_send_paused'")
                .SingleOrDefaultAsync(ct);
            return value != "false";
        }, ct);

    public Task<ReminderPlanner.OrgReminderSettings> GetSettingsAsync(CancellationToken ct = default)
        => ctx.InTxAsync(() => ReminderDataEfAdapter.LoadSettingsAsync(ctx, tenant, ct), ct);

    public Task<IReadOnlyList<QueuedNotification>> GetQueuedExternalAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<QueuedNotification>>(async () =>
            await ctx.Notifications.AsNoTracking()
                .Where(n => n.IsExternal && n.Status == NotificationStatus.Queued)
                .OrderBy(n => n.CreatedAt)   // FIFO — älteste zuerst ans Tageslimit
                .Select(n => new QueuedNotification(
                    n.Id, n.Template, n.RecipientCustomerId, n.RecipientEmail, n.RelatedTaskId))
                .ToListAsync(ct), ct);

    public Task<int> CountSentTodayAsync(CancellationToken ct = default)
        => ctx.InTxAsync(() =>
        {
            // „Heute" ist der BERLINER Kalendertag: Fensterbeginn ist dessen 00:00 in UTC
            // (WmTime.DayStartUtc), nicht die UTC-Mitternacht des Datums. Sonst begänne das
            // Zählfenster erst um 01:00/02:00 Berliner Zeit und ein manueller Lauf zwischen
            // 00:00 und 02:00 Berlin zählte den heutigen Versand zu niedrig — das Tageslimit
            // (Massen-Fehlversand-Schutz) griffe dann zu spät. clock.Today ist bereits Berlin.
            var dayStart = Wm.Infrastructure.Common.WmTime.DayStartUtc(clock.Today);
            return ctx.Notifications.AsNoTracking()
                .CountAsync(n => n.IsExternal && n.SentAt != null && n.SentAt >= dayStart, ct);
        }, ct);

    public Task<bool> HasValidConsentAsync(Guid customerId, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.Customers.AsNoTracking()
            .AnyAsync(c => c.Id == customerId && c.DeletedAt == null
                           && c.EmailConsent && c.Email != null, ct), ct);

    public Task<int> ReclaimStaleSendingAsync(TimeSpan olderThan, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Wiederanlauf (Migration 063): Zeilen, die länger als die Frist in 'sending' hängen,
            // stammen aus einem abgestürzten Lauf (Deploy/Neustart/OOM) — sie gingen sonst still
            // verloren. Zurück auf 'queued', damit dieser Lauf sie zustellt. Zeilen OHNE claimed_at
            // (Altbestand vor 063) werden bewusst mitgenommen: sie können nur aus einem früheren,
            // abgebrochenen Lauf stammen. Die Frist schützt parallel laufende Versände.
            var cutoff = DateTimeOffset.UtcNow - olderThan;
            return await ctx.Notifications
                .Where(n => n.IsExternal && n.Status == NotificationStatus.Sending
                            && (n.ClaimedAt == null || n.ClaimedAt < cutoff))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.Status, NotificationStatus.Queued)
                    .SetProperty(n => n.ClaimedAt, (DateTimeOffset?)null)
                    .SetProperty(n => n.StatusDetail,
                        "Wiederanlauf: vorheriger Sendelauf wurde unterbrochen — erneut eingereiht."), ct);
        }, ct);

    public Task<bool> ClaimForSendAsync(Guid notificationId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Exklusiv beanspruchen: 'queued' → 'sending', ATOMAR und nur wenn noch 'queued'.
            // 0 Zeilen ⇒ ein paralleler Lauf war schneller (oder fremde Org/RLS) ⇒ nicht senden.
            // claimed_at datiert die Beanspruchung (Grundlage des Wiederanlaufs, Migration 063).
            var updated = await ctx.Notifications
                .Where(n => n.Id == notificationId && n.Status == NotificationStatus.Queued)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.Status, NotificationStatus.Sending)
                    .SetProperty(n => n.ClaimedAt, DateTimeOffset.UtcNow), ct);
            return updated > 0;
        }, ct);

    public Task RequeueAsync(Guid notificationId, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // Rollback nach FEHLGESCHLAGENEM Versand: 'sending' → 'queued' (nur wenn noch 'sending').
            // Kein Wurf bei 0 Zeilen — die Zeile wurde dann bereits anderweitig fortgeschrieben.
            await ctx.Notifications
                .Where(n => n.Id == notificationId && n.Status == NotificationStatus.Sending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.Status, NotificationStatus.Queued)
                    .SetProperty(n => n.ClaimedAt, (DateTimeOffset?)null)
                    .SetProperty(n => n.StatusDetail, (string?)null), ct);
        }, ct);

    public Task MarkSentAsync(Guid notificationId, string recipientEmail, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            // recipient_email wird MIT geschrieben: im Testmodus ist der reale
            // Empfänger die Betriebsadresse — das Journal muss die Wahrheit zeigen.
            var updated = await ctx.Notifications
                .Where(n => n.Id == notificationId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.Status, NotificationStatus.Sent)
                    .SetProperty(n => n.SentAt, DateTimeOffset.UtcNow)
                    .SetProperty(n => n.ClaimedAt, (DateTimeOffset?)null)
                    .SetProperty(n => n.RecipientEmail, recipientEmail)
                    .SetProperty(n => n.StatusDetail, (string?)null), ct);
            if (updated == 0)
                throw new InvalidOperationException($"Notification {notificationId} nicht gefunden (oder fremde Org — RLS).");
        }, ct);

    public Task MarkBlockedAsync(Guid notificationId, string reason, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var updated = await ctx.Notifications
                .Where(n => n.Id == notificationId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.Status, NotificationStatus.Blocked)
                    .SetProperty(n => n.StatusDetail, reason), ct);
            if (updated == 0)
                throw new InvalidOperationException($"Notification {notificationId} nicht gefunden (oder fremde Org — RLS).");
        }, ct);
}

/// <summary>
/// B4: EF-Adapter für IWeeklyDigestDataPort. Grobfilter laut Portvertrag:
/// terminale Stati (completed/cancelled/failed) fliegen raus — KEINE Zählregel
/// des WeeklyDigest.Compute braucht sie (überfällig zählt nur offene, fällig
/// nur due, unbestätigt nur scheduled). Die Regeln selbst bleiben im Domänencode.
/// </summary>
public sealed class WeeklyDigestDataEfAdapter(WmDbContext ctx, ITenantContext tenant)
    : IWeeklyDigestDataPort
{
    private static readonly TaskStatus[] Terminal =
        [TaskStatus.Completed, TaskStatus.Cancelled, TaskStatus.Failed];

    public Task<DigestRecipient?> GetRecipientAsync(CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var orgId = tenant.RequiredOrganizationId;
            var org = await ctx.Organizations.AsNoTracking()
                .Where(o => o.Id == orgId)
                .Select(o => new { o.Name, o.Email })
                .SingleAsync(ct);
            return string.IsNullOrWhiteSpace(org.Email)
                ? null                                    // keine Zieladresse ⇒ kein Digest
                : new DigestRecipient(org.Name, org.Email);
        }, ct);

    public Task<IReadOnlyList<WeeklyDigest.TaskInfo>> GetTasksAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<WeeklyDigest.TaskInfo>>(async () =>
            await ctx.MaintenanceTasks.AsNoTracking()
                .Where(t => !Terminal.Contains(t.Status))
                .Select(t => new WeeklyDigest.TaskInfo(
                    t.Id, t.Status, t.DueFrom, t.DueUntil, t.ScheduledStart))
                .ToListAsync(ct), ct);

    // Retention-Zählung (ADR-0041) — GLEICHE Regel wie der Bericht (CustomerRepository
    // .RetentionCandidatesAsync): soft-gelöscht, Frist überschritten, noch nicht
    // anonymisiert (Sentinel display_name ≠ 'Gelöschter Kunde'). Org-gescopet (RLS).
    public Task<int> GetRetentionDueCountAsync(int retentionYears, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var cutoff = DateTimeOffset.UtcNow.AddYears(-retentionYears);
            return await ctx.Customers.AsNoTracking()
                .CountAsync(c => c.DeletedAt != null && c.DeletedAt < cutoff
                    && c.DisplayName != "Gelöschter Kunde", ct);
        }, ct);
}
