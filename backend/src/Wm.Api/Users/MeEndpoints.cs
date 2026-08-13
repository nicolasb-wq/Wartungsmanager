using Wm.Api.Common;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Users;

public sealed record MeDto(
    Guid Id, string Email, string DisplayName, string Role, Guid OrganizationId,
    string OrgName, bool ExternalMailTestMode);

/// <summary>Profil des eingeloggten Nutzers — die UI liest daraus u. a. die Rolle
/// (Admin sieht die Benutzerverwaltung).</summary>
public static class MeEndpoints
{
    public static void MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/me", async (HttpContext http, MeRepository repo, CancellationToken ct) =>
        {
            var userId = Guid.Parse(http.User.FindFirst("sub")!.Value);
            var p = await repo.GetProfileAsync(userId, ct);
            return p is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Benutzer nicht gefunden.")
                : Results.Ok(new MeDto(p.Id, p.Email, p.DisplayName, EnumWire.ToWire(p.Role),
                    p.OrganizationId, p.OrgName, p.ExternalMailTestMode));
        }).RequireAuthorization("any");   // auch Kunde: das Frontend liest hier die Rolle (Etappe B)
    }
}
