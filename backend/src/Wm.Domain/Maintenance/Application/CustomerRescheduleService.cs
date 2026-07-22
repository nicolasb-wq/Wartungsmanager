using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// ADR-0049 — login-loses Verschieben durch den Kunden (Etappe ②). Der Endpoint läuft
/// AUSSERHALB der Auth-Middleware; dieser Service trägt die Sicherheitslast:
///  1. HMAC-Signatur prüfen (RescheduleToken)
///  2. Aufgabe AUSSCHLIESSLICH aus dem validierten Token ableiten (nie aus Requestwerten)
///  3. Wunschtermin fachlich prüfen (Aufgabe verschiebbar? Datum im erlaubten Fenster?)
/// Der Wunsch ist ein REQUEST — das Büro bestätigt ihn; kein direktes Umbuchen über den
/// öffentlichen Pfad (kein Doppelbuchungs-Risiko). Fehlerfälle liefern KEINE Details
/// (kein Enumerations-Signal): ungültiger/abgelaufener Token ⇒ einheitlich „Denied".
/// </summary>
public sealed class CustomerRescheduleService(ICustomerReschedulePort port, byte[] secret, IClock clock)
{
    public abstract record ViewResult
    {
        public sealed record Ok(RescheduleView View, IReadOnlyList<DateOnly> Suggestions,
            DateOnly MinDate, DateOnly MaxDate) : ViewResult;
        public sealed record Denied : ViewResult;
    }

    public abstract record SubmitResult
    {
        public sealed record Ok(DateOnly RequestedDate) : SubmitResult;
        public sealed record Denied : SubmitResult;               // Token ungültig/Aufgabe weg
        public sealed record Invalid(string Reason) : SubmitResult;  // Datum/Status unpassend
    }

    public async Task<ViewResult> GetAsync(string token, CancellationToken ct = default)
    {
        if (!RescheduleToken.TryValidate(token, secret, out var taskId)) return new ViewResult.Denied();
        var view = await port.GetViewAsync(taskId, ct);
        if (view is null || !RescheduleWindow.IsReschedulable(view.Status)) return new ViewResult.Denied();

        var today = clock.Today;
        return new ViewResult.Ok(view,
            RescheduleWindow.Suggestions(view.DueFrom, view.DueUntil, today),
            RescheduleWindow.MinDate(view.DueFrom, today), view.DueUntil);
    }

    public async Task<SubmitResult> SubmitAsync(string token, DateOnly date, CancellationToken ct = default)
    {
        if (!RescheduleToken.TryValidate(token, secret, out var taskId)) return new SubmitResult.Denied();
        var view = await port.GetViewAsync(taskId, ct);
        if (view is null) return new SubmitResult.Denied();
        if (!RescheduleWindow.IsReschedulable(view.Status))
            return new SubmitResult.Invalid("Dieser Termin kann nicht mehr online verschoben werden.");
        if (!RescheduleWindow.IsAllowed(date, view.DueFrom, view.DueUntil, clock.Today))
            return new SubmitResult.Invalid("Bitte ein Datum innerhalb des möglichen Zeitraums wählen.");

        var ok = await port.SetRequestedDateAsync(taskId, date, ct);
        return ok ? new SubmitResult.Ok(date) : new SubmitResult.Denied();
    }
}

/// <summary>Was der Kunde auf der Verschiebe-Seite sieht (keine fremden Daten).</summary>
public sealed record RescheduleView(
    string CustomerName, string AssetLabel, TaskStatus Status,
    DateOnly DueFrom, DateOnly DueUntil, DateTimeOffset? ScheduledStart,
    string OrgName, DateOnly? AlreadyRequestedDate);

/// <summary>
/// Reine Regeln fürs Verschiebe-Fenster (unit-getestet). Der Kunde darf innerhalb des
/// Fälligkeitsfensters ab MORGEN wählen. Die Vorschläge sind zunächst schlicht (Werktage
/// im Fenster); Etappe ③ ersetzt sie durch „Tage, an denen ein Techniker eh in der Nähe ist".
/// </summary>
public static class RescheduleWindow
{
    private static readonly TaskStatus[] Reschedulable =
        [TaskStatus.Due, TaskStatus.Postponed, TaskStatus.Scheduled, TaskStatus.Confirmed];

    public static bool IsReschedulable(TaskStatus s) => Array.IndexOf(Reschedulable, s) >= 0;

    /// <summary>Frühestes wählbares Datum: morgen, aber nicht vor Fensterbeginn.</summary>
    public static DateOnly MinDate(DateOnly dueFrom, DateOnly today)
    {
        var tomorrow = today.AddDays(1);
        return dueFrom > tomorrow ? dueFrom : tomorrow;
    }

    public static bool IsAllowed(DateOnly date, DateOnly dueFrom, DateOnly dueUntil, DateOnly today)
        => date >= MinDate(dueFrom, today) && date <= dueUntil;

    public static IReadOnlyList<DateOnly> Suggestions(
        DateOnly dueFrom, DateOnly dueUntil, DateOnly today, int max = 6)
    {
        var result = new List<DateOnly>();
        for (var d = MinDate(dueFrom, today); d <= dueUntil && result.Count < max; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                result.Add(d);
        return result;
    }
}

public interface ICustomerReschedulePort
{
    /// <summary>
    /// Login-lose Erst-Suche EINER Aufgabe (org-übergreifend, via reschedule_task_lookup-
    /// Policy), danach leitet der Adapter den Tenant-Scope aus deren Org ab und liest die
    /// Anzeigedaten strikt in diesem Scope. null, wenn die Aufgabe nicht existiert.
    /// </summary>
    Task<RescheduleView?> GetViewAsync(Guid taskId, CancellationToken ct = default);

    /// <summary>Setzt Wunschdatum + Zeitstempel der Aufgabe (im abgeleiteten Scope);
    /// false, wenn nicht gefunden.</summary>
    Task<bool> SetRequestedDateAsync(Guid taskId, DateOnly date, CancellationToken ct = default);
}
