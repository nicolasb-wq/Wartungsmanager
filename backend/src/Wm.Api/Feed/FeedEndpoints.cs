using Wm.Domain.Maintenance;
using Wm.Domain.Maintenance.Application;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Feed;

/// <summary>Feed-Secret (HMAC) — Prod per ENV, Dev-Fallback in Program.cs.</summary>
public sealed class FeedOptions
{
    public byte[] Secret { get; set; } = [];
}

/// <summary>
/// B6 §8 — ICS-Feed (SICHERHEITSKRITISCH). Der anonyme Feed-Endpoint läuft
/// AUSSERHALB der Auth-Middleware; der IcsFeedService trägt die volle
/// Sicherheitslast (HMAC, tokenVersion-Widerruf, Scope aus Token-User), jeder
/// Fehlerfall ⇒ einheitlich 404. Die /me/feed-url-Endpoints sind authentifiziert.
/// </summary>
public static class FeedEndpoints
{
    public static void MapFeedEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/v1/me/feed-url").RequireAuthorization();

        me.MapGet("/", async (HttpContext http, MeRepository repo, FeedOptions opt, CancellationToken ct) =>
        {
            var userId = UserId(http);
            var version = await repo.GetTokenVersionAsync(userId, ct);
            return version is { } v
                ? Results.Ok(new { url = FeedUrl(http, IcsFeedToken.Create(userId, v, opt.Secret)) })
                : Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Benutzer nicht gefunden.");
        });

        me.MapPost("/rotate", async (HttpContext http, MeRepository repo, FeedOptions opt, CancellationToken ct) =>
        {
            var userId = UserId(http);
            var version = await repo.RotateTokenVersionAsync(userId, ct);   // zählt hoch → alte URLs tot
            return version is { } v
                ? Results.Ok(new { url = FeedUrl(http, IcsFeedToken.Create(userId, v, opt.Secret)) })
                : Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Benutzer nicht gefunden.");
        });

        // ANONYM, außerhalb der Auth-Middleware. Kalender-Apps können sich nicht einloggen.
        app.MapGet("/feed/{token}.ics", async (string token, IcsFeedService service, CancellationToken ct) =>
        {
            var result = await service.GetFeedAsync(token, DateTimeOffset.UtcNow, ct);
            return result is IcsFeedService.FeedResult.Ok ok
                ? Results.Text(ok.IcsContent, "text/calendar", System.Text.Encoding.UTF8)
                : Results.NotFound();   // ungültig/widerrufen/unbekannt: einheitlich, kein Detail
        });
    }

    private static Guid UserId(HttpContext http)
        => Guid.Parse(http.User.FindFirst("sub")!.Value);

    private static string FeedUrl(HttpContext http, string token)
        => $"{http.Request.Scheme}://{http.Request.Host}/feed/{token}.ics";
}
