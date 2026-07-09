using Wm.Domain.Maintenance;

namespace Wm.Domain.Maintenance.Application;

/// <summary>
/// AP 5.3: Kalender-Feed je Techniker über signierten Token OHNE Login.
/// Der Endpoint läuft AUSSERHALB der Auth-Middleware (Kalender-Apps können sich
/// nicht anmelden) — daher trägt DIESER Service die komplette Sicherheitslast:
///  1. HMAC-Signatur prüfen (IcsFeedToken)
///  2. tokenVersion gegen DB abgleichen (Widerruf: User zählt Version hoch →
///     alle alten URLs werden ungültig)
///  3. Tenant/Org + Termine AUSSCHLIESSLICH aus dem validierten Token-User ableiten
///     — NIE aus einem Request-Parameter (sonst Fremdkalender-Zugriff)
///  4. ICS bauen (IcsCalendar, pure)
///
/// Fehlerfälle liefern KEINE Details nach außen (kein User-Enumeration-Signal):
/// ungültiger Token, falsche Version und unbekannter User ergeben alle dasselbe
/// Ergebnis (FeedResult.Denied) — der Endpoint antwortet einheitlich 404.
/// </summary>
public sealed class IcsFeedService(IIcsFeedPort port, byte[] feedSecret)
{
    public abstract record FeedResult
    {
        public sealed record Ok(string IcsContent) : FeedResult;
        public sealed record Denied : FeedResult;
    }

    public async Task<FeedResult> GetFeedAsync(string token, DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        // (1) Signatur
        if (!IcsFeedToken.TryValidate(token, feedSecret, out var userId, out var tokenVersion))
            return new FeedResult.Denied();

        // (2)+(3) User laden UND Version prüfen in einem Zug — der Port liefert nur,
        // was zur AKTUELLEN Org des Users gehört (Tenant-Scope aus dem Token-User).
        var feedUser = await port.GetFeedUserAsync(userId, ct);
        if (feedUser is null) return new FeedResult.Denied();          // unbekannt/inaktiv
        if (feedUser.TokenVersion != tokenVersion) return new FeedResult.Denied();  // widerrufen

        // (4) Termine des Users laden (Port ist bereits auf dessen Org/Identität begrenzt)
        var events = await port.GetUpcomingEventsAsync(userId, ct);
        var ics = IcsCalendar.Build(
            calendarName: $"Wartungen — {feedUser.DisplayName}",
            events: events,
            generatedAtUtc: nowUtc);
        return new FeedResult.Ok(ics);
    }
}

public sealed record FeedUser(Guid UserId, string DisplayName, int TokenVersion);

public interface IIcsFeedPort
{
    /// <summary>
    /// Liefert den (aktiven) Feed-User samt aktueller tokenVersion, oder null,
    /// wenn der User nicht existiert/inaktiv ist. Der Adapter MUSS über alle Orgs
    /// hinweg suchen dürfen (der Feed läuft ohne Tenant-Kontext), aber danach
    /// ausschließlich Daten dieses Users/dieser Org zurückgeben.
    /// </summary>
    Task<FeedUser?> GetFeedUserAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Kommende terminierte/bestätigte Einsätze des Users als ICS-Events.</summary>
    Task<IReadOnlyList<IcsCalendar.IcsEvent>> GetUpcomingEventsAsync(Guid userId, CancellationToken ct = default);
}
