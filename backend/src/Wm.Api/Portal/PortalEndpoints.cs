using Wm.Api.Common;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Portal;

public sealed record PortalMeDto(
    Guid CustomerId, string DisplayName, string? Email, string? Phone,
    string? Street, string? PostalCode, string? City, string OrgName);

/// <summary>
/// Etappe B — Kundenportal (/api/v1/portal/*). NUR Rolle Kunde (Policy "portal"), rein
/// LESEND. Der Kundenbezug kommt ausschließlich aus dem JWT-Claim "cust" (nie aus der
/// Anfrage); jede Query begrenzt darauf. Fehlt der Claim (dürfte durch das Rollen-Gate nicht
/// vorkommen), wird abgewiesen statt zu raten.
/// </summary>
public static class PortalEndpoints
{
    public static void MapPortalEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/portal").RequireAuthorization("portal");

        api.MapGet("/me", async (HttpContext http, PortalRepository repo, CancellationToken ct) =>
        {
            if (http.ActorCustomerId() is not { } cust) return Results.Forbid();
            var me = await repo.MeAsync(cust, ct);
            return me is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Kundendatensatz nicht gefunden.")
                : Results.Ok(new PortalMeDto(me.Id, me.DisplayName, me.Email, me.Phone,
                    me.Street, me.PostalCode, me.City, me.OrgName));
        });

        // Eigene Rechnungen — reuse der geprüften Kunden-Abfrage (filtert auf customer_id +
        // Org-RLS, berechnet den offenen Saldo). Der Kunde sieht nur seine gestellten Belege.
        api.MapGet("/invoices", async (HttpContext http, InvoiceRepository repo, CancellationToken ct) =>
        {
            if (http.ActorCustomerId() is not { } cust) return Results.Forbid();
            return Results.Ok(await repo.ByCustomerAsync(cust, ct));
        });
    }
}
