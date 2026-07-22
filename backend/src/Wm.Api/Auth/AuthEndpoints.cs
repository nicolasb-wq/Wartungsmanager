using System.Text.RegularExpressions;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Auth;

public sealed record RegisterRequest(string OrgName, string Email, string Password);
public sealed record LoginRequest(string Email, string Password);
/// <summary>Access-Token im Body (RAM des Clients); Refresh-Token NUR im HttpOnly-Cookie.</summary>
public sealed record TokenResponse(string Token);
/// <summary>Stufe-2.2 — App-Antwort: Refresh-Token zusätzlich im Body, damit die
/// native App ihn in sicherer Ablage (Keychain/Keystore) hält. NUR für App-Clients
/// (Header X-Auth-Transport: body) — Browser erhalten ihn NIE im Body (HttpOnly-Cookie).</summary>
public sealed record AppTokenResponse(string Token, string RefreshToken, DateTimeOffset RefreshExpiresAt);
/// <summary>App-Transport: Refresh-/Logout-Token kommt im Body statt im Cookie.</summary>
public sealed record RefreshTokenBody(string? RefreshToken);

/// <summary>
/// B5 — Vertrag §1 + Entscheidung 2 (Refresh als HttpOnly-Secure-SameSite=Strict-
/// Cookie, Access-Token im Body). Fehler als RFC-7807 problem+json, deutsche
/// Detailtexte. Rate-Limit gegen Brute-Force: gekettet pro IP + pro Konto (Program.cs).
///
/// Stufe-2.2 (Multi-Plattform, ADR-0018): ADDITIVER App-Transport. Native Clients
/// (WebView unter https://localhost, kein Cookie-Rückweg zum API-Host) senden den
/// Header „X-Auth-Transport: body". Für sie reist der Refresh-Token im BODY (rein
/// wie raus), verwahrt in Keychain/Keystore. Der Browser-Weg (HttpOnly-Cookie) ist
/// UNVERÄNDERT — er sendet den Header nie. Das Auth-MODELL (JWT-Claims, Rotation,
/// Diebstahl-Erkennung, Mandantentrennung) ist bei beiden identisch (AuthService).
/// </summary>
public static class AuthEndpoints
{
    private const string CookieName = "wm_refresh";
    private const string TransportHeader = "X-Auth-Transport";

    /// <summary>App-Client, wenn er den Body-Transport ausdrücklich anfordert.</summary>
    private static bool IsAppClient(HttpContext http)
        => http.Request.Headers.TryGetValue(TransportHeader, out var v)
           && string.Equals(v, "body", StringComparison.OrdinalIgnoreCase);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        // Rate-Limit: über den GlobalLimiter (Program.cs) nach Pfad — gekettet pro IP
        // (großzügig) UND pro Konto/E-Mail (eng). KEINE benannte Endpoint-Policy mehr,
        // weil eine solche nur EINEN Partitionsschlüssel kennt und nicht ketten kann.
        var group = app.MapGroup("/api/v1/auth");

        group.MapPost("/register", async (
            RegisterRequest req, AuthService auth, HttpContext http, IHostEnvironment env,
            CancellationToken ct) =>
        {
            var problems = ValidateRegistration(req);
            if (problems.Count > 0)
                return Results.ValidationProblem(problems, title: "Registrierung unvollständig");

            try
            {
                var result = await auth.RegisterAsync(req.OrgName.Trim(), req.Email.Trim(), req.Password, ct);
                if (IsAppClient(http))
                    return Results.Created("/api/v1/auth/register",
                        new AppTokenResponse(result.AccessToken, result.RefreshToken, result.RefreshExpiresAt));
                SetRefreshCookie(http, result, env);
                return Results.Created("/api/v1/auth/register", new TokenResponse(result.AccessToken));
            }
            catch (DuplicateEmailException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict,
                    title: "E-Mail bereits vergeben");
            }
        });

        group.MapPost("/login", async (
            LoginRequest req, AuthService auth, HttpContext http, IHostEnvironment env,
            CancellationToken ct) =>
        {
            var result = await auth.LoginAsync(req.Email?.Trim() ?? "", req.Password ?? "", ct);
            if (result is null)
                return Unauthorized();

            if (IsAppClient(http))
                return Results.Ok(
                    new AppTokenResponse(result.AccessToken, result.RefreshToken, result.RefreshExpiresAt));
            SetRefreshCookie(http, result, env);
            return Results.Ok(new TokenResponse(result.AccessToken));
        });

        group.MapPost("/refresh", async (
            AuthService auth, HttpContext http, IHostEnvironment env, CancellationToken ct) =>
        {
            var app = IsAppClient(http);
            // App-Weg: Token AUSSCHLIESSLICH aus dem Body lesen — nie aus dem Cookie.
            // Das schließt eine XSS-Exfiltration: Ein Browser-Skript könnte zwar den
            // Header setzen, hat aber keinen Zugriff auf den HttpOnly-Cookie, und wir
            // spiegeln ihn hier bewusst NICHT in eine JS-lesbare Body-Antwort.
            string? refreshToken;
            if (app)
            {
                var body = await ReadRefreshBodyAsync(http, ct);
                refreshToken = body?.RefreshToken;
            }
            else
            {
                http.Request.Cookies.TryGetValue(CookieName, out refreshToken);
            }
            if (string.IsNullOrEmpty(refreshToken))
                return Unauthorized();

            var result = await auth.RefreshAsync(refreshToken, ct);
            if (result is null)
            {
                if (!app) DeleteRefreshCookie(http, env);   // toter/widerrufener Token: Cookie aufräumen
                return Unauthorized();
            }

            if (app)
                return Results.Ok(
                    new AppTokenResponse(result.AccessToken, result.RefreshToken, result.RefreshExpiresAt));
            SetRefreshCookie(http, result, env);   // Rotation: neues Cookie bei jedem Refresh
            return Results.Ok(new TokenResponse(result.AccessToken));
        });

        group.MapPost("/logout", async (
            AuthService auth, HttpContext http, IHostEnvironment env, CancellationToken ct) =>
        {
            string? refreshToken;
            if (IsAppClient(http))
                refreshToken = (await ReadRefreshBodyAsync(http, ct))?.RefreshToken;
            else
                http.Request.Cookies.TryGetValue(CookieName, out refreshToken);

            if (!string.IsNullOrEmpty(refreshToken))
                await auth.LogoutAsync(refreshToken, ct);

            DeleteRefreshCookie(http, env);   // Browser: Cookie weg. App ignoriert es.
            return Results.NoContent();
        });
    }

    /// <summary>Refresh-/Logout-Body tolerant lesen (leer/kein JSON ⇒ null ⇒ 401 oben).</summary>
    private static async Task<RefreshTokenBody?> ReadRefreshBodyAsync(HttpContext http, CancellationToken ct)
    {
        try { return await http.Request.ReadFromJsonAsync<RefreshTokenBody>(ct); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static IResult Unauthorized()
        => Results.Problem(detail: "Anmeldung fehlgeschlagen — Zugangsdaten oder Sitzung ungültig.",
            statusCode: StatusCodes.Status401Unauthorized, title: "Nicht angemeldet");

    private static Dictionary<string, string[]> ValidateRegistration(RegisterRequest req)
    {
        var problems = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(req.OrgName))
            problems["orgName"] = ["Der Betriebsname darf nicht leer sein."];
        if (string.IsNullOrWhiteSpace(req.Email)
            || !Regex.IsMatch(req.Email.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            problems["email"] = ["Bitte eine gültige E-Mail-Adresse angeben."];
        if (string.IsNullOrEmpty(req.Password) || req.Password.Length < 10)
            problems["password"] = ["Das Passwort braucht mindestens 10 Zeichen."];
        return problems;
    }

    private static void SetRefreshCookie(HttpContext http, AuthResult result, IHostEnvironment env)
        => http.Response.Cookies.Append(CookieName, result.RefreshToken, CookieOptionsFor(env, result.RefreshExpiresAt));

    private static void DeleteRefreshCookie(HttpContext http, IHostEnvironment env)
        => http.Response.Cookies.Delete(CookieName, CookieOptionsFor(env, expires: null));

    private static CookieOptions CookieOptionsFor(IHostEnvironment env, DateTimeOffset? expires)
        => new()
        {
            HttpOnly = true,
            // Dev läuft über http://localhost — Secure-Cookies würden dort nie ankommen.
            Secure = !env.IsDevelopment(),
            SameSite = SameSiteMode.Strict,
            Path = "/api/v1/auth",   // Cookie reist NUR zu den Auth-Endpoints
            Expires = expires,
            IsEssential = true,
        };
}
