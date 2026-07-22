using Wm.Domain.Maintenance;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Domain.Messaging;

/// <summary>
/// AP 6.2 Nr. 6: Inhalt des internen Wochen-Digests (montags an Admin/Büro).
/// Zählregeln — bewusst hier zentral definiert statt verstreut in SQL:
///  * überfällig:  Fälligkeitsfenster komplett vorbei (due_until &lt; heute),
///                 Status noch offen (nicht completed/cancelled/failed)
///  * fällig:      offene Aufgabe (due) im AKTUELLEN Monat, nicht überfällig
///  * unbestätigt: terminiert (scheduled), Termin beginnt in den nächsten 7 Tagen,
///                 Kunde hat noch nicht bestätigt — das Büro soll nachfassen
/// </summary>
public static class WeeklyDigest
{
    public sealed record TaskInfo(
        Guid TaskId, TaskStatus Status, DateOnly DueFrom, DateOnly DueUntil,
        DateTimeOffset? ScheduledStart);

    public sealed record Digest(int Overdue, int DueThisMonth, int UnconfirmedNext7Days, int RetentionDue = 0)
    {
        public bool HasContent => Overdue + DueThisMonth + UnconfirmedNext7Days + RetentionDue > 0;
    }

    /// <param name="retentionDue">Anzahl soft-gelöschter Kunden über der Aufbewahrungs-
    /// frist, die noch anonymisiert werden müssen (ADR-0035/0041). Kommt NICHT aus den
    /// Aufgaben, sondern separat (eigene Zählung) — deshalb als Parameter.</param>
    public static Digest Compute(
        IReadOnlyCollection<TaskInfo> tasks, DateOnly today, int retentionDue = 0)
    {
        static bool Open(TaskStatus s) => s is not (TaskStatus.Completed
            or TaskStatus.Cancelled or TaskStatus.Failed);

        int overdue = tasks.Count(t => Open(t.Status) && t.DueUntil < today);

        int dueThisMonth = tasks.Count(t =>
            t.Status == TaskStatus.Due
            && t.DueFrom.Year == today.Year && t.DueFrom.Month == today.Month
            && t.DueUntil >= today);

        var horizon = today.AddDays(7);
        int unconfirmed = tasks.Count(t =>
            t.Status == TaskStatus.Scheduled
            && t.ScheduledStart is { } start
            && DateOnly.FromDateTime(start.UtcDateTime) >= today
            && DateOnly.FromDateTime(start.UtcDateTime) < horizon);

        return new Digest(overdue, dueThisMonth, unconfirmed, Math.Max(0, retentionDue));
    }

    /// <summary>Klartext-Rendering fürs Mail-Template (HTML macht Phase 6/AP 6.1).</summary>
    public static string RenderText(Digest d, string orgName)
    {
        if (!d.HasContent)
            return $"Guten Morgen, {orgName}!\nDiese Woche ist alles im grünen Bereich — " +
                   "keine überfälligen Wartungen, nichts Unbestätigtes.";

        var lines = new List<string> { $"Guten Morgen, {orgName}! Ihr Wochenüberblick:" };
        if (d.Overdue > 0)
            lines.Add($"⚠ {d.Overdue} Wartung{(d.Overdue == 1 ? " ist" : "en sind")} ÜBERFÄLLIG.");
        if (d.DueThisMonth > 0)
            lines.Add($"• {d.DueThisMonth} Wartung{(d.DueThisMonth == 1 ? "" : "en")} diesen Monat fällig.");
        if (d.UnconfirmedNext7Days > 0)
            lines.Add($"• {d.UnconfirmedNext7Days} Termin{(d.UnconfirmedNext7Days == 1 ? "" : "e")} " +
                      "in den nächsten 7 Tagen noch unbestätigt — bitte nachfassen.");
        if (d.RetentionDue > 0)
            lines.Add($"🗂 {d.RetentionDue} gelöschte{(d.RetentionDue == 1 ? "r Kunde ist" : " Kunden sind")} " +
                      "zur Datenaufbewahrung fällig (Anonymisierung ausstehend) — " +
                      "Einstellungen → Datenaufbewahrung.");
        return string.Join('\n', lines);
    }
}
