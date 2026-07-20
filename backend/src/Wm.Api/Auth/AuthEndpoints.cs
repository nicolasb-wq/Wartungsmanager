using System.Text.RegularExpressions;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Auth;

public sealed record RegisterRequest(string OrgName, string Email, string Password);
public sealed record LoginRequest(string Email, string Password);
/// <summary>Access-Token im Body (RAM des Clients); Refresh-Token NUR im HttpOnly-Cookie.</summary>
public sealed record TokenResponse(string Token);

/// <summary>
/// B5 — Vertrag §1 + Entscheidung 2 (Refresh als HttpOnly-Secure-SameSite=Strict-
/// Cookie, Access-Token im Body). Fehler als RFC-7807 problem+json, deutsche
/// Detailtexte. Rate-Limit „auth" gegen Brute-Force (Program.cs).
/// </summary>
public static class AuthEndpoints
{
    private const string CookieName = "wm_refresh";

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").RequireRateLimiting("auth");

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

            SetRefreshCookie(http, result, env);
            return Results.Ok(new TokenResponse(result.AccessToken));
        });

        group.MapPost("/refresh", async (
            AuthService auth, HttpContext http, IHostEnvironment env, CancellationToken ct) =>
        {
            if (!http.Request.Cookies.TryGetValue(CookieName, out var refreshToken)
                || string.IsNullOrEmpty(refreshToken))
                return Unauthorized();

            var result = await auth.RefreshAsync(refreshToken, ct);
            if (result is null)
            {
                DeleteRefreshCookie(http, env);   // toter/widerrufener Token: Cookie aufräumen
                return Unauthorized();
            }

            SetRefreshCookie(http, result, env);   // Rotation: neues Cookie bei jedem Refresh
            return Results.Ok(new TokenResponse(result.AccessToken));
        });

        group.MapPost("/logout", async (
            AuthService auth, HttpContext http, IHostEnvironment env, CancellationToken ct) =>
        {
            if (http.Request.Cookies.TryGetValue(CookieName, out var refreshToken)
                && !string.IsNullOrEmpty(refreshToken))
                await auth.LogoutAsync(refreshToken, ct);

            DeleteRefreshCookie(http, env);
            return Results.NoContent();
        });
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
