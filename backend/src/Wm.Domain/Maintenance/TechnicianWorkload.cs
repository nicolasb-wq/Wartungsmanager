namespace Wm.Domain.Maintenance;

/// <summary>
/// ADR-0051 (Etappe ④a) — Techniker-Übersicht fürs Büro. Die Zählregeln bleiben zentral
/// im Domänencode (wie WeeklyDigest.Compute), nicht im SQL: der Adapter liefert die flachen
/// zugewiesenen Aufgaben, hier entsteht daraus je Techniker die Auslastung + Terminlisten.
/// </summary>
public static class TechnicianWorkload
{
    // Aktiv/offen (zählt zur „Auslastung"/zum Rückstand) vs. terminal (erledigt/storniert).
    private static readonly TaskStatus[] Open =
        [TaskStatus.Due, TaskStatus.Scheduled, TaskStatus.Confirmed, TaskStatus.InProgress, TaskStatus.Postponed];

    // Ein „Termin" ist eine Aufgabe mit gesetztem ScheduledStart (vor Ort geplant/gewesen).
    private static readonly TaskStatus[] Appointmentish =
        [TaskStatus.Scheduled, TaskStatus.Confirmed, TaskStatus.InProgress, TaskStatus.Completed, TaskStatus.Failed];

    public static bool IsOpen(TaskStatus s) => Array.IndexOf(Open, s) >= 0;

    /// <summary>
    /// Baut je Techniker die Übersicht. <paramref name="rows"/> sind ALLE zugewiesenen
    /// Aufgaben, die der Adapter grob vorgefiltert hat (offen ODER mit Termin im jüngeren
    /// Vergangenheits-/Zukunftsfenster). <paramref name="customersMax"/>/<paramref name="pastMax"/>
    /// begrenzen die Listen fürs UI.
    /// </summary>
    public static IReadOnlyList<TechnicianOverview> Compute(
        IReadOnlyList<(Guid Id, string Name, int CapacityPerWeek)> technicians,
        IReadOnlyList<AssignedTaskRow> rows,
        DateOnly today,
        int customersMax = 20,
        int pastMax = 5)
    {
        var byTech = rows.ToLookup(r => r.TechnicianId);
        var in7 = today.AddDays(7);

        var result = new List<TechnicianOverview>();
        foreach (var (id, name, capacity) in technicians)
        {
            var mine = byTech[id].ToList();

            var upcoming = mine
                .Where(r => r.ScheduledStart is { } s
                            && DateOnly.FromDateTime(s.UtcDateTime) >= today
                            && Array.IndexOf(Appointmentish, r.Status) >= 0
                            && r.Status != TaskStatus.Completed && r.Status != TaskStatus.Failed)
                .OrderBy(r => r.ScheduledStart)
                .ToList();

            var recentPast = mine
                .Where(r => r.ScheduledStart is { } s
                            && DateOnly.FromDateTime(s.UtcDateTime) < today
                            && Array.IndexOf(Appointmentish, r.Status) >= 0)
                .OrderByDescending(r => r.ScheduledStart)
                .Take(pastMax)
                .ToList();

            var openTasks = mine.Where(r => IsOpen(r.Status)).ToList();

            var customers = openTasks
                .Select(r => r.CustomerName)
                .Distinct()
                .OrderBy(n => n, StringComparer.CurrentCulture)
                .Take(customersMax)
                .ToList();

            var next7 = upcoming.Count(r =>
                DateOnly.FromDateTime(r.ScheduledStart!.Value.UtcDateTime) < in7);

            result.Add(new TechnicianOverview(
                id, name,
                UpcomingCount: upcoming.Count,
                Next7Count: next7,
                OpenCount: openTasks.Count,
                Customers: customers,
                Upcoming: upcoming.Select(Appt).ToList(),
                RecentPast: recentPast.Select(Appt).ToList(),
                UnreadCount: 0,   // ADR-0052 (④b): der Adapter füllt den Nachrichten-Zähler nach
                CapacityPerWeek: capacity));   // C2 (ADR-0057): effektive Soll-Kapazität (Termine/Woche)
        }
        return result;
    }

    private static TechnicianAppointment Appt(AssignedTaskRow r) => new(
        r.TaskId, r.ScheduledStart!.Value, r.CustomerName, r.AssetLabel, r.City, r.Status);
}

/// <summary>Flache zugewiesene Aufgabe (Adapter-Eingang für <see cref="TechnicianWorkload"/>).</summary>
public sealed record AssignedTaskRow(
    Guid TechnicianId, Guid TaskId, DateTimeOffset? ScheduledStart,
    string CustomerName, string AssetLabel, string City, TaskStatus Status);

/// <summary>Ein Termin in der Techniker-Übersicht (vergangen oder kommend).</summary>
public sealed record TechnicianAppointment(
    Guid TaskId, DateTimeOffset Start, string CustomerName, string AssetLabel, string City, TaskStatus Status);

/// <summary>Auslastung + Kontext eines Technikers fürs Büro. <see cref="UnreadCount"/> =
/// ungelesene Nachrichten VOM Techniker (ADR-0052 ④b), vom Adapter nachgefüllt.</summary>
public sealed record TechnicianOverview(
    Guid Id, string Name,
    int UpcomingCount, int Next7Count, int OpenCount,
    IReadOnlyList<string> Customers,
    IReadOnlyList<TechnicianAppointment> Upcoming,
    IReadOnlyList<TechnicianAppointment> RecentPast,
    int UnreadCount,
    int CapacityPerWeek);   // C2 (ADR-0057): Soll-Kapazität (Termine/Woche); Next7Count/CapacityPerWeek = Auslastung
