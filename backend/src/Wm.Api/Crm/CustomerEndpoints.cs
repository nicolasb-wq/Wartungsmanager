using Wm.Api.Common;
using Wm.Infrastructure.Audit;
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

        // DSGVO-Anonymisierung (ADR-0025): überschreibt/entfernt ALLE PII des Kunden
        // unwiederbringlich (auch in eingefrorenen Protokollen), Struktur bleibt.
        // Bewusst ADMIN-gated (schärfer als das office-Soft-Delete) und auditiert —
        // die Anonymisierung selbst bleibt als Verarbeitungsnachweis im Audit-Log.
        group.MapPost("/{id:guid}/anonymize", async (
            Guid id, CustomerRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var ok = await repo.AnonymizeAsync(id, ct);
            if (!ok)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Kunde nicht gefunden.");
            await audit.AppendAsync(http.ActorUserId(), "customer.anonymized", "customer", id.ToString(),
                "Kunde DSGVO-anonymisiert — personenbezogene Daten unwiderruflich entfernt.", ct);
            return Results.NoContent();
        }).RequireAuthorization("admin");

        // DSGVO-Auskunft (Art. 15, ADR-0029): liefert den vollständigen personenbezogenen
        // Datenbestand des Kunden als herunterladbares JSON. Wie die Anonymisierung
        // ADMIN-gated und auditiert (die Auskunft selbst ist eine protokollpflichtige
        // Verarbeitung). Read-only; RLS stellt sicher, dass nur die eigene Org sichtbar ist.
        group.MapGet("/{id:guid}/export", async (
            Guid id, CustomerRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var export = await repo.ExportAsync(id, ct);
            if (export is null)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Kunde nicht gefunden.");
            await audit.AppendAsync(http.ActorUserId(), "customer.exported", "customer", id.ToString(),
                "DSGVO-Auskunft (Art. 15) erstellt — personenbezogener Datenbestand exportiert.", ct);
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"kunde-{id}-auskunft.json\"";
            return Results.Json(export);
        }).RequireAuthorization("admin");

        // DSGVO-Auskunft als PDF (ADR-0042): dieselbe Datenbasis wie der JSON-Export,
        // aber als menschenlesbares, ausdruckbares Dokument (Art. 15 — der Betroffene
        // soll die Auskunft in verständlicher Form erhalten). Gerendert über dieselbe
        // HTML→PDF-Brücke wie das Protokoll-PDF. Ebenfalls admin-gated + auditiert.
        group.MapGet("/{id:guid}/export.pdf", async (
            Guid id, CustomerRepository repo, MeRepository me,
            Wm.Infrastructure.Pdf.IProtocolPdfRenderer renderer,
            AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var export = await repo.ExportAsync(id, ct);
            if (export is null)
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Nicht gefunden",
                    detail: "Kunde nicht gefunden.");
            var actor = http.ActorUserId();
            var profile = actor is { } uid ? await me.GetProfileAsync(uid, ct) : null;
            var html = Wm.Infrastructure.Pdf.CustomerExportHtmlDocument.Render(export, profile?.OrgName ?? "");
            var pdf = await renderer.RenderAsync(html, ct);
            await audit.AppendAsync(http.ActorUserId(), "customer.exported.pdf", "customer", id.ToString(),
                "DSGVO-Auskunft (Art. 15) als PDF erstellt.", ct);
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"kunde-{id}-auskunft.pdf\"";
            return Results.File(pdf, "application/pdf");
        }).RequireAuthorization("admin");

        // Datenaufbewahrung (ADR-0035): listet soft-gelöschte Kunden, deren Löschung
        // länger als die Aufbewahrungsfrist zurückliegt (Default 10 Jahre, konfigurierbar
        // via Retention:CustomerYears) und die noch PII tragen. Read-only Bericht;
        // der Admin stößt die Anonymisierung je Kandidat über /{id}/anonymize an
        // (Modus „Bericht + Bestätigung" — die Anonymisierung ist unwiderruflich).
        group.MapGet("/retention-candidates", async (
            CustomerRepository repo, Wm.Domain.Crm.RetentionPolicy retention, CancellationToken ct) =>
        {
            var cutoff = retention.CutoffFrom(DateTimeOffset.UtcNow);
            var due = await repo.RetentionCandidatesAsync(cutoff, ct);
            return Results.Ok(new RetentionInfoDto(retention.CustomerYears, cutoff,
                due.Select(c => new RetentionCustomerDto(c.Id, c.DisplayName, c.DeletedAt)).ToList()));
        }).RequireAuthorization("admin");
    }
}

/// <summary>Datenaufbewahrungs-Bericht (ADR-0035): Frist + Stichtag + fällige Kandidaten.</summary>
public sealed record RetentionInfoDto(
    int RetentionYears, DateTimeOffset Cutoff, IReadOnlyList<RetentionCustomerDto> Customers);
public sealed record RetentionCustomerDto(Guid Id, string DisplayName, DateTimeOffset? DeletedAt);
