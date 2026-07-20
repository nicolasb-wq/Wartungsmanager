using Wm.Api.Common;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Crm;

/// <summary>B6 — Kunden-Endpoints (Vertrag §2). Alle authentifiziert; Org kommt
/// aus dem Token (TenantClaimMiddleware), nie aus dem Body.</summary>
public static class CustomerEndpoints
{
    public static void MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/customers").RequireAuthorization();

        group.MapGet("/", async (
            string? search, int? page, int? pageSize, CustomerRepository repo, CancellationToken ct) =>
        {
            var pp = PageParams.From(page, pageSize);
            var (items, total) = await repo.ListAsync(search, pp.Skip, pp.PageSize, ct);
            return Results.Ok(new Paged<CustomerDto>(
                items.Select(CustomerDto.From).ToList(), pp.Page, pp.PageSize, total));
        });

        group.MapGet("/{id:guid}", async (Guid id, CustomerRepository repo, CancellationToken ct) =>
        {
            var c = await repo.GetAsync(id, ct);
            return c is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Kunde nicht gefunden.")
                : Results.Ok(CustomerDto.From(c));
        });

        // Schreibzugriffe sind Büro/Dispo (ADR-0014); Lesen bleibt für alle Rollen.
        group.MapPost("/", async (CustomerInput input, CustomerRepository repo, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            var created = await repo.CreateAsync(input.ToEntity(), ct);
            return Results.Created($"/api/v1/customers/{created.Id}", CustomerDto.From(created));
        }).RequireAuthorization("office");

        group.MapPut("/{id:guid}", async (
            Guid id, CustomerInput input, CustomerRepository repo, CancellationToken ct) =>
        {
            if (input.Validate() is { } problem) return problem;
            var updated = await repo.UpdateAsync(id, input.ToEntity(), ct);
            return updated is null
                ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Kunde nicht gefunden.")
                : Results.Ok(CustomerDto.From(updated));
        }).RequireAuthorization("office");

        group.MapDelete("/{id:guid}", async (Guid id, CustomerRepository repo, CancellationToken ct) =>
        {
            var ok = await repo.SoftDeleteAsync(id, ct);
            return ok
                ? Results.NoContent()
                : Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Kunde nicht gefunden.");
        }).RequireAuthorization("office");
    }
}
