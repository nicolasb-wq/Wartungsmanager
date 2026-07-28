using Wm.Api.Common;
using Wm.Domain.Identity;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Users;

public sealed record UserDto(
    Guid Id, string Email, string DisplayName, string Role, bool IsActive, int? WeeklyCapacity)
{
    public static UserDto From(AppUser u)
        => new(u.Id, u.Email, u.DisplayName, EnumWire.ToWire(u.Role), u.IsActive, u.WeeklyCapacity);
}

public sealed record CreateUserRequest(
    string? Email, string? DisplayName, string? Role, string? Password, int? WeeklyCapacity,
    // Etappe B: nur für Rolle „kunde" — der verknüpfte Kunden-Datensatz.
    Guid? CustomerId);
public sealed record UpdateUserRequest(
    string? DisplayName, string? Role, bool IsActive, int? WeeklyCapacity);
public sealed record SetPasswordRequest(string? Password);

/// <summary>
/// AP 2.x — Benutzerverwaltung der eigenen Organisation. NUR Admins (Policy
/// "admin"). RLS bindet alles an die eigene Org; Doppel-E-Mail ⇒ 409. Ein Admin
/// kann sich NICHT selbst die Admin-Rolle entziehen oder sich deaktivieren
/// (Selbst-Aussperr-Schutz).
/// </summary>
public static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/users").RequireAuthorization("admin");

        api.MapGet("/", async (UserService svc, CancellationToken ct) =>
            Results.Ok((await svc.ListAsync(ct)).Select(UserDto.From).ToList()));

        api.MapPost("/", async (
            CreateUserRequest req, UserService svc, AuditLogger audit, HttpContext http,
            CancellationToken ct) =>
        {
            var v = new Validator()
                .Require("displayName", req.DisplayName, "Der Name darf nicht leer sein.")
                .Email("email", req.Email)
                .Require("email", req.Email, "Bitte eine gültige E-Mail-Adresse angeben.")
                .Check(req.Password is { Length: >= 10 }, "password", "Das Passwort braucht mindestens 10 Zeichen.")
                .Check(req.WeeklyCapacity is null or (>= 1 and <= 200), "weeklyCapacity",
                    "Die Kapazität muss leer oder zwischen 1 und 200 Terminen/Woche liegen.")
                .Check(TryRole(req.Role, out var role), "role", RoleError)
                .Check(role != UserRole.Kunde || req.CustomerId is not null, "customerId",
                    "Für einen Kundenzugang bitte den zugehörigen Kunden angeben.");
            if (v.ToResult() is { } problem) return problem;

            try
            {
                var user = await svc.CreateAsync(
                    req.Email!.Trim(), req.DisplayName!.Trim(), role, req.Password!, req.WeeklyCapacity,
                    req.CustomerId, ct);
                await audit.AppendAsync(http.ActorUserId(), "user.created", "app_user", user.Id.ToString(),
                    $"Benutzer {user.DisplayName} ({user.Email}) als {RoleLabel(user.Role)} angelegt.", ct);
                return Results.Created($"/api/v1/users/{user.Id}", UserDto.From(user));
            }
            catch (DuplicateEmailException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict,
                    title: "E-Mail bereits vergeben");
            }
        });

        api.MapPut("/{id:guid}", async (
            Guid id, UpdateUserRequest req, HttpContext http, UserService svc, AuditLogger audit,
            CancellationToken ct) =>
        {
            var v = new Validator()
                .Require("displayName", req.DisplayName, "Der Name darf nicht leer sein.")
                .Check(req.WeeklyCapacity is null or (>= 1 and <= 200), "weeklyCapacity",
                    "Die Kapazität muss leer oder zwischen 1 und 200 Terminen/Woche liegen.")
                .Check(TryRole(req.Role, out var role), "role", RoleError);
            if (v.ToResult() is { } problem) return problem;

            // Selbst-Aussperr-Schutz: die eigene Admin-Rolle/Aktivierung nicht entziehen.
            var self = Guid.Parse(http.User.FindFirst("sub")!.Value);
            if (id == self && (role != UserRole.Admin || !req.IsActive))
                return Validator.Single("role",
                    "Du kannst dir nicht selbst die Admin-Rolle entziehen oder dich deaktivieren.");

            var user = await svc.UpdateAsync(id, req.DisplayName!.Trim(), role, req.IsActive, req.WeeklyCapacity, ct);
            if (user is null)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Benutzer nicht gefunden.");

            await audit.AppendAsync(http.ActorUserId(), "user.updated", "app_user", user.Id.ToString(),
                $"Benutzer {user.DisplayName} geändert: Rolle {RoleLabel(user.Role)}, "
                + (user.IsActive ? "aktiv" : "deaktiviert") + ".", ct);
            return Results.Ok(UserDto.From(user));
        });

        api.MapPost("/{id:guid}/password", async (
            Guid id, SetPasswordRequest req, UserService svc, AuditLogger audit,
            HttpContext http, CancellationToken ct) =>
        {
            if (req.Password is not { Length: >= 10 })
                return Validator.Single("password", "Das Passwort braucht mindestens 10 Zeichen.");
            if (!await svc.SetPasswordAsync(id, req.Password, ct))
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Benutzer nicht gefunden.");
            // Prüfbefund P-14: Das Zurücksetzen eines Passworts war die EINZIGE der drei
            // Benutzer-Mutationen ohne Audit-Eintrag (user.created/user.updated hatten einen).
            // Genau dieser Vorgang gehört aber lückenlos protokolliert.
            await audit.AppendAsync(http.ActorUserId(), "user.password_reset", "app_user", id.ToString(),
                "Passwort zurückgesetzt; alle offenen Sitzungen des Benutzers widerrufen.", ct);
            return Results.NoContent();
        });
    }

    private const string RoleError =
        "Ungültige Rolle (administrator, geschaeftsfuehrer, disponent, buero/office oder monteur/technician).";

    private static bool TryRole(string? wire, out UserRole role)
        => EnumWire.TryParse(wire, out role);

    private static string RoleLabel(UserRole role) => role switch
    {
        UserRole.Admin => "Administrator",
        UserRole.Geschaeftsfuehrer => "Geschäftsführer",
        UserRole.Disponent => "Disponent",
        UserRole.Office => "Büro",
        UserRole.Technician => "Monteur",
        UserRole.Kunde => "Kunde",
        _ => role.ToString(),
    };
}
