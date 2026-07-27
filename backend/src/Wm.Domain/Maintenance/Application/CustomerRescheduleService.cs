using TaskStatus = Wm.Domain.Maintenance.TaskStatus;

namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// Z-5 — Lebensdauer und Übergangsfrist des Verschiebe-Tokens.
///
/// <paramref name="Lifetime"/>: Wie lange ein AUSGESTELLTER Link gilt. 90 Tage sind großzügig
/// gewählt: die Erinnerung geht 7/2/1 Tage vor Fälligkeit raus, der Kunde soll auch nach dem
/// Urlaub noch reagieren können — aber eben nicht in zwei Jahren noch.
///
/// <paramref name="AcceptLegacy"/>: Alt-Token (Format ohne Ausstellzeitpunkt) weiter annehmen.
/// Steht auf true, damit bereits verschickte Erinnerungs-Mails beim Aufspielen dieser Version
/// nicht schlagartig tote Links enthalten. NACH der Übergangsfrist auf false stellen
/// (deploy/.env: Reschedule__AcceptLegacyTokens=false) — steht in GO-LIVE.md. Jede Nutzung
/// eines Alt-Tokens wird protokolliert, man sieht also, wann keine mehr kommen.
/// </summary>
public sealed record RescheduleTokenOptions(TimeSpan Lifetime, bool AcceptLegacy)
{
    public static readonly RescheduleTokenOptions Default = new(TimeSpan.FromDays(90), true);
}

/// <summary>
/// ADR-0049 — login-loses Verschieben durch den Kunden (Etappe ②). Der Endpoint läuft
/// AUSSERHALB der Auth-Middleware; dieser Service trägt die Sicherheitslast:
///  1. HMAC-Signatur prüfen (RescheduleToken)
///  2. Aufgabe AUSSCHLIESSLICH aus dem validierten Token ableiten (nie aus Requestwerten)
///  3. Wunschtermin fachlich prüfen (Aufgabe verschiebbar? Datum im erlaubten Fenster?)
/// Der Wunsch ist ein REQUEST — das Büro bestätigt ihn; kein direktes Umbuchen über den
/// öffentlichen Pfad (kein Doppelbuchungs-Risiko). Fehlerfälle liefern KEINE Details
/// (kein Enumerations-Signal): ungültiger/abgelaufener Token ⇒ einheitlich „Denied".
///
/// Z-5 (Etappe 6) ergänzt zwei Prüfungen: der Token LÄUFT AB (Ausstellzeitpunkt steckt
/// signiert im Token), und er lässt sich WIDERRUFEN (Wasserzeichen an der Aufgabe).
/// </summary>
public sealed class CustomerRescheduleService(
    ICustomerReschedulePort port, byte[] secret, IClock clock,
    RescheduleTokenOptions? tokenOptions = null, Action<Guid>? onLegacyToken = null)
{
    private readonly RescheduleTokenOptions _tok = tokenOptions ?? RescheduleTokenOptions.Default;

    /// <summary>Signatur + Ablauf. Null ⇒ abgelehnt (ohne Angabe des Grundes nach außen).</summary>
    private RescheduleToken.Parsed? Pruefe(string token)
        => RescheduleToken.TryValidate(token, secret, clock.Now, _tok.Lifetime, _tok.AcceptLegacy);

    /// <summary>
    /// Z-5 — Widerruf. Ein Token ist widerrufen, wenn die Aufgabe ein Wasserzeichen trägt und
    /// der Token NICHT nachweislich danach ausgestellt wurde. Alt-Token können ihr Alter nicht
    /// belegen und sind bei gesetztem Wasserzeichen deshalb IMMER tot — jede andere Auslegung
    /// würde den Widerruf aushebeln.
    /// </summary>
    private static bool Widerrufen(RescheduleToken.Parsed p, RescheduleView v)
        => v.RevokedBefore is { } grenze && (p.IssuedAt is null || p.IssuedAt < grenze);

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
        if (Pruefe(token) is not { } parsed) return new ViewResult.Denied();
        var taskId = parsed.TaskId;
        var view = await port.GetViewAsync(taskId, ct);
        if (view is null || !RescheduleWindow.IsReschedulable(view.Status)) return new ViewResult.Denied();
        if (Widerrufen(parsed, view)) return new ViewResult.Denied();
        if (parsed.IsLegacy) onLegacyToken?.Invoke(taskId);

        var today = clock.Today;
        var minDate = RescheduleWindow.MinDate(view.DueFrom, today);
        // ADR-0050 (Etappe ③): Vorschläge = NUR Tage, an denen in der PLZ-Region der
        // Aufgabe ohnehin schon ein Techniker-Termin geplant ist. Keine Nähe ⇒ keine
        // Chips (der Kunde wählt dann frei per Datumsfeld) — bewusst, statt beliebige
        // Werktage vorzuschlagen, an denen niemand in der Nähe wäre.
        var nearby = await port.GetNearbyDaysAsync(taskId, minDate, view.DueUntil, 6, ct);
        return new ViewResult.Ok(view, nearby, minDate, view.DueUntil);
    }

    public async Task<SubmitResult> SubmitAsync(string token, DateOnly date, CancellationToken ct = default)
    {
        if (Pruefe(token) is not { } parsed) return new SubmitResult.Denied();
        var taskId = parsed.TaskId;
        var view = await port.GetViewAsync(taskId, ct);
        if (view is null) return new SubmitResult.Denied();
        if (Widerrufen(parsed, view)) return new SubmitResult.Denied();
        if (parsed.IsLegacy) onLegacyToken?.Invoke(taskId);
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
    string OrgName, DateOnly? AlreadyRequestedDate,
    // A3 (ADR-0068): Rechtstexte des Betriebs — auf einer öffentlichen Kundenseite
    // gehören Impressum + Datenschutz rechtlich hin. Aus dem bereits im Org-Scope
    // gejointen organization-Datensatz; null, wenn der Betrieb sie nicht gepflegt hat.
    string? Impressum = null, string? Datenschutz = null,
    // Z-5: NICHT für die Anzeige — Widerrufs-Wasserzeichen der Aufgabe. Liegt hier, weil der
    // Adapter die Aufgabe ohnehin schon liest; ein zweiter Port-Aufruf wäre eine Abfrage mehr
    // auf einem öffentlichen, unauthentifizierten Pfad.
    DateTimeOffset? RevokedBefore = null);

/// <summary>
/// Reine Regeln fürs Verschiebe-Fenster (unit-getestet). Der Kunde darf innerhalb des
/// Fälligkeitsfensters ab MORGEN wählen. Die Vorschläge liefert seit Etappe ③ die
/// PLZ-Nähe-Query (ADR-0050, <see cref="ICustomerReschedulePort.GetNearbyDaysAsync"/>) —
/// hier bleiben nur die Fenster-Grenzen (MinDate / IsAllowed).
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
}

/// <summary>
/// ADR-0050 (③) / ADR-0058 (C3) — „Nähe" per PLZ-Region, frei/offline, kein Geodienst.
/// ZWEISTUFIG: am nächsten ist gleiche engere Region (die ersten
/// <see cref="NarrowPrefixLength"/> = 3 Stellen, z. B. „201"), noch nah ist gleiche
/// Leitregion (die ersten <see cref="RegionPrefixLength"/> = 2 Stellen, z. B. „20").
/// <see cref="Tier"/> liefert die Stufe (0 näher, 1 weiter, null nicht nah) — der Adapter
/// schlägt so 3-stellig-nahe Tage ZUERST vor und füllt mit 2-stellig-nahen auf.
/// </summary>
public static class PlzProximity
{
    public const int RegionPrefixLength = 2;   // Leitregion (z. B. „20" = Großraum Hamburg)
    public const int NarrowPrefixLength = 3;   // engere Region (C3, z. B. „201")

    /// <summary>Leitregion-Präfix (2-stellig) einer PLZ; null, wenn zu kurz/leer.</summary>
    public static string? RegionOf(string? postalCode) => Prefix(postalCode, RegionPrefixLength);

    /// <summary>Engeres Präfix (3-stellig) einer PLZ; null, wenn zu kurz/leer.</summary>
    public static string? NarrowRegionOf(string? postalCode) => Prefix(postalCode, NarrowPrefixLength);

    private static string? Prefix(string? postalCode, int len)
    {
        var plz = postalCode?.Trim();
        return string.IsNullOrEmpty(plz) || plz.Length < len ? null : plz[..len];
    }

    /// <summary>Nähe-Stufe zweier PLZ: 0 = gleiche engere (3-stellige) Region,
    /// 1 = nur gleiche Leitregion (2-stellig), null = nicht nah / PLZ fehlt. Kleiner = näher.</summary>
    public static int? Tier(string? ownPlz, string? otherPlz)
    {
        var broad = RegionOf(ownPlz);
        if (broad is null || RegionOf(otherPlz) != broad) return null;   // nicht mal Leitregion geteilt
        var narrow = NarrowRegionOf(ownPlz);
        return narrow is not null && NarrowRegionOf(otherPlz) == narrow ? 0 : 1;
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

    /// <summary>
    /// ADR-0050 (③): Tage im Fenster [<paramref name="fromInclusive"/>,
    /// <paramref name="toInclusive"/>], an denen in der PLZ-Region DIESER Aufgabe bereits
    /// ein Techniker-Termin (terminiert/bestätigt) geplant ist — aufsteigend, ohne
    /// Duplikate, höchstens <paramref name="max"/>. Leer, wenn die Aufgabe keine PLZ hat
    /// oder keine Nähe-Termine existieren. Läuft im aus der Aufgabe abgeleiteten Org-Scope.
    /// </summary>
    Task<IReadOnlyList<DateOnly>> GetNearbyDaysAsync(
        Guid taskId, DateOnly fromInclusive, DateOnly toInclusive, int max, CancellationToken ct = default);
}
