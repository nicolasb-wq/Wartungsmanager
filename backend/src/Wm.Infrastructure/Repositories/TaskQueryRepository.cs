using Microsoft.EntityFrameworkCore;
using Wm.Domain.Identity;
using Wm.Infrastructure.Persistence;
using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Infrastructure.Repositories;

/// <summary>Denormalisierte Aufgabenzeile fürs Büro (Vertrag §5 TaskDto).</summary>
public sealed record TaskRow(
    Guid Id, string AssetLabel, string CustomerName, string PostalCode, string City,
    TaskStatus Status, DateOnly DueFrom, DateOnly DueUntil, Guid? TechnicianId,
    DateTimeOffset? ScheduledStart, DateTimeOffset? ScheduledEnd,
    DateOnly? CustomerRequestedDate);

public sealed record TechnicianRow(Guid Id, string Name);

/// <summary>
/// B6 — Lesezugriffe für Aufgabenliste + Techniker (Vertrag §5). Join
/// Task→Plan→Anlage→Objekt→Kunde liefert die Anzeigefelder; gelöschte Kunden
/// werden per WHERE ausgeblendet (kein soft-gelöschter Datensatz nach außen).
/// </summary>
public sealed class TaskQueryRepository(WmDbContext ctx)
{
    /// <summary>
    /// Z-5 — alle bereits verschickten Verschiebe-Links dieser Aufgabe ungültig machen.
    /// Setzt das Wasserzeichen auf JETZT; danach gilt nur noch ein Link, der später
    /// ausgestellt wurde. Läuft im Tenant-Scope (RLS + Query-Filter), eine fremde Aufgabe
    /// ist damit schlicht nicht sichtbar ⇒ 0 betroffene Zeilen ⇒ false ⇒ 404.
    /// </summary>
    public Task<bool> RevokeRescheduleLinksAsync(Guid taskId, DateTimeOffset now, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
            await ctx.MaintenanceTasks.Where(t => t.Id == taskId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RescheduleRevokedBefore, now), ct) > 0, ct);

    /// <summary>
    /// Abgeschlossene Vergangenheit: aus DIESEN Zuständen führt kein Weg zurück
    /// (<see cref="Wm.Domain.Maintenance.TaskStateMachine"/>), sie sind reine Historie. <c>failed</c> gehört
    /// ausdrücklich NICHT dazu — eine fehlgeschlagene Wartung muss das Büro neu
    /// terminieren, egal wie alt sie ist.
    /// </summary>
    private static readonly TaskStatus[] Archiv = [TaskStatus.Completed, TaskStatus.Cancelled];

    /// <summary>Vorgabe-Rückschau in Monaten für die abgeschlossene Historie.</summary>
    public const int DefaultHistoryMonths = 12;

    /// <summary>
    /// Letzte Sicherung gegen eine entgleiste Antwort. Mit dem Historienfenster liegt
    /// eine realistische Antwort bei rund 2 Zeilen je Anlage — diese Grenze greift also
    /// erst weit jenseits der Zielgröße. Sie ist ein Netz, kein Seitenumbruch.
    /// </summary>
    public const int MaxRows = 5000;

    /// <summary>Wurde die Antwort an <see cref="MaxRows"/> abgeschnitten?</summary>
    public sealed record TaskList(IReadOnlyList<TaskRow> Rows, bool Truncated);

    // Zwischenschritt bewusst als ANONYMER Typ (new { t, a, pr, c }): nur den
    // durchschaut EF für Filter/Sort. Ein benannter Record als Zwischentyp bricht
    // die Übersetzung (500-Befund) — die Projektion auf TaskRow kommt zuletzt.
    /// <param name="historyMonths">
    /// Wie weit die abgeschlossene Historie ZURÜCKreicht. <c>null</c> = unbegrenzt
    /// (Export/Prüfung), <c>0</c> = keine Rückschau — die Grenze ist dann HEUTE, was
    /// heute oder später fällig ist, liegt gar nicht in der Vergangenheit und bleibt
    /// drin (sonst gäbe es einen Sprung zwischen 0 und 1).
    /// Der Befund dahinter: die Liste lieferte JEDE Aufgabe der Organisation seit
    /// Inbetriebnahme — bei zwölf Monaten Vorausplanung je Anlage wächst das mit jedem
    /// Betriebsjahr weiter, ohne dass irgendeine Ansicht die Altdaten je zeigt (alle fünf
    /// rechnen gegen HEUTE: überfällig, dieser Monat, heute, diese Woche). Und der
    /// Techniker spiegelt die ganze Antwort in den Offline-Speicher seines Telefons.
    /// Deshalb wird nach FACHLICHER Bedeutung begrenzt statt nach Seiten: Offenes bleibt
    /// IMMER vollständig (auch jahrealt Überfälliges), nur Erledigtes/Abgesagtes bekommt
    /// ein Fenster. Damit ändert sich an keiner der fünf Ansichten etwas — Seitenumbruch
    /// hätte dagegen die Offline-Spiegelung und jede der Ansichten zerlegt.
    /// </param>
    public Task<TaskList> ListAsync(
        TaskStatus? status, int? year, int? month, string? postalCodePrefix,
        int? historyMonths = DefaultHistoryMonths, CancellationToken ct = default)
        => ctx.InTxAsync(async () =>
        {
            var q = from t in ctx.MaintenanceTasks.AsNoTracking()
                    join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
                    join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
                    join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
                    join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
                    where c.DeletedAt == null
                    select new { t, a, pr, c };

            if (historyMonths is { } hm)
            {
                // Grenze über die LOKALE Kalenderrechnung (WmTime), nicht über UTC-Tage:
                // sonst verschiebt sich das Fenster je nach Serverzeitzone um einen Tag.
                //
                // Gemessen wird am FÄLLIGKEITSMONAT (due_from) — der Aufgabe fehlt ein
                // Zeitstempel „wann wurde sie abgeschlossen". Bewusste Folge: eine Wartung,
                // die länger als das Fenster überfällig war und HEUTE erledigt wird,
                // verlässt die Liste sofort (sie gehört zu einem alten Fälligkeitsmonat).
                // Sie bleibt vollständig in der Anlagenakte und im Protokoll; die
                // Aufgabenliste sagt ihre Achse ausdrücklich dazu. Ein eigenes closed_at
                // wäre die genauere Achse, müsste aber an JEDEM Übergang nach
                // completed/cancelled mitgeschrieben werden — eine vergessene Stelle ließe
                // Aufgaben still verschwinden, und genau das soll die Grenze verhindern.
                var cutoff = Common.WmTime.Today().AddMonths(-hm);
                q = q.Where(x => !Archiv.Contains(x.t.Status) || x.t.DueFrom >= cutoff);
            }

            if (status is { } s) q = q.Where(x => x.t.Status == s);
            if (year is { } y && month is { } m)
                q = q.Where(x => x.t.DueFrom.Year == y && x.t.DueFrom.Month == m);
            if (!string.IsNullOrEmpty(postalCodePrefix))
                q = q.Where(x => x.pr.PostalCode != null && x.pr.PostalCode.StartsWith(postalCodePrefix));

            // Eine Zeile ÜBER die Grenze holen: nur so ist „abgeschnitten" erkennbar,
            // ohne ein zweites COUNT über denselben Join zu fahren.
            var rows = await q
                // Aufsteigend nach Fälligkeit: schneidet das Netz doch einmal, fällt das
                // FERNE Ende weg — das Dringende (überfällig, jetzt fällig) bleibt drin.
                .OrderBy(x => x.t.DueFrom).ThenBy(x => x.c.DisplayName).ThenBy(x => x.t.Id)
                .Take(MaxRows + 1)
                .Select(x => new TaskRow(
                    x.t.Id, x.a.Label, x.c.DisplayName, x.pr.PostalCode ?? "", x.pr.City ?? "",
                    x.t.Status, x.t.DueFrom, x.t.DueUntil, x.t.AssignedUserId,
                    x.t.ScheduledStart, x.t.ScheduledEnd, x.t.CustomerRequestedDate))
                .ToListAsync(ct);

            return rows.Count > MaxRows
                ? new TaskList(rows.Take(MaxRows).ToList(), Truncated: true)
                : new TaskList(rows, Truncated: false);
        }, ct);

    public Task<TaskRow?> GetByIdAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(() => (
            from t in ctx.MaintenanceTasks.AsNoTracking()
            join p in ctx.MaintenancePlans.AsNoTracking() on t.PlanId equals p.Id
            join a in ctx.Assets.AsNoTracking() on p.AssetId equals a.Id
            join pr in ctx.Properties.AsNoTracking() on a.PropertyId equals pr.Id
            join c in ctx.Customers.AsNoTracking() on pr.CustomerId equals c.Id
            where c.DeletedAt == null && t.Id == id
            select new TaskRow(
                t.Id, a.Label, c.DisplayName, pr.PostalCode ?? "", pr.City ?? "",
                t.Status, t.DueFrom, t.DueUntil, t.AssignedUserId,
                t.ScheduledStart, t.ScheduledEnd, t.CustomerRequestedDate)
        ).SingleOrDefaultAsync(ct), ct);

    public Task<IReadOnlyList<TechnicianRow>> TechniciansAsync(CancellationToken ct = default)
        => ctx.InTxAsync<IReadOnlyList<TechnicianRow>>(async () => await ctx.Users.AsNoTracking()
            .Where(u => u.Role == UserRole.Technician && u.IsActive)
            .OrderBy(u => u.DisplayName)
            .Select(u => new TechnicianRow(u.Id, u.DisplayName))
            .ToListAsync(ct), ct);

    public Task<bool> TechnicianExistsAsync(Guid id, CancellationToken ct = default)
        => ctx.InTxAsync(() => ctx.Users
            .AnyAsync(u => u.Id == id && u.Role == UserRole.Technician && u.IsActive, ct), ct);
}
