using Wm.Api.Common;
using Wm.Domain.Sales;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Mail;
using Wm.Infrastructure.Pdf;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Sales;

public sealed record CreateQuoteRequest(Guid? CustomerId, IReadOnlyList<Guid>? DefectIds, string? Title);
public sealed record QuoteLineDto(string Description, decimal Quantity, int UnitPriceCents);
public sealed record UpdateQuoteRequest(string? Title, string? Notes, IReadOnlyList<QuoteLineDto>? Lines);
public sealed record SetQuoteStatusRequest(string Status);

/// <summary>
/// D1 (ADR-0060) — Angebote (office-only). Erstellen (leer für einen Kunden ODER aus offenen
/// Mängeln, die dabei auf „angeboten" gehen), Liste, Detail, Entwurf bearbeiten, Statuswechsel.
/// Geld in Cent; Summen rechnet der Server. Kein PDF (Folgeschritt D1b).
/// </summary>
public static class QuoteEndpoints
{
    public static void MapQuoteEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/quotes").RequireAuthorization("billing");

        api.MapGet("/", async (int? page, int? pageSize, QuoteRepository repo, CancellationToken ct) =>
        {
            var p = PageParams.From(page, pageSize);
            var items = await repo.ListAsync((p.Page - 1) * p.PageSize, p.PageSize, ct);
            return Results.Ok(new Paged<QuoteListRow>(items, p.Page, p.PageSize, await repo.CountAsync(ct)));
        });

        api.MapGet("/{id:guid}", async (Guid id, QuoteRepository repo, CancellationToken ct) =>
        {
            var q = await repo.GetAsync(id, ct);
            return q is null ? NotFound() : Results.Ok(q);
        });

        api.MapPost("/", async (
            CreateQuoteRequest req, QuoteRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var defectIds = req.DefectIds ?? [];
            if (req.CustomerId is null && defectIds.Count == 0)
                return Validator.Single("customerId", "Bitte einen Kunden wählen oder Mängel übernehmen.");

            var (error, id) = await repo.CreateAsync(req.CustomerId, defectIds, req.Title, ct);
            if (error != CreateQuoteError.None || id is null)
                return error switch
                {
                    CreateQuoteError.DefectsNotFound =>
                        Results.Problem(statusCode: 404, title: "Nicht gefunden", detail: "Mindestens ein Mangel wurde nicht gefunden."),
                    CreateQuoteError.DefectsNotOpen =>
                        Validator.Single("defectIds", "Nur offene Mängel können in ein Angebot übernommen werden."),
                    CreateQuoteError.MixedCustomers =>
                        Validator.Single("defectIds", "Die Mängel gehören zu verschiedenen Kunden — bitte je Kunde ein Angebot."),
                    _ => Validator.Single("customerId", "Kunde nicht gefunden."),
                };

            var q = await repo.GetAsync(id.Value, ct);
            await audit.AppendAsync(http.ActorUserId(), "quote.created", "quote", id.Value.ToString(),
                $"Angebot Nr. {q!.Number} für {q.CustomerName} angelegt ({q.Lines.Count} Positionen).", ct);
            return Results.Created($"/api/v1/quotes/{id}", q);
        });

        api.MapPut("/{id:guid}", async (
            Guid id, UpdateQuoteRequest req, QuoteRepository repo, CancellationToken ct) =>
        {
            var lines = (req.Lines ?? []).Select((l, i) => (l, i)).ToList();
            var v = new Validator();
            foreach (var (l, i) in lines)
            {
                v.Check(!string.IsNullOrWhiteSpace(l.Description), $"lines[{i}].description", "Beschreibung fehlt.");
                v.Check(l.Quantity > 0, $"lines[{i}].quantity", "Menge muss größer als 0 sein.");
                v.Check(l.UnitPriceCents >= 0, $"lines[{i}].unitPriceCents", "Preis darf nicht negativ sein.");
            }
            if (v.ToResult() is { } problem) return problem;

            var mapped = (req.Lines ?? []).Select(l => new QuoteLineInput(l.Description, l.Quantity, l.UnitPriceCents)).ToList();
            var ok = await repo.UpdateDraftAsync(id, req.Title, req.Notes, mapped, ct);
            if (ok is null) return NotFound();
            if (ok == false)
                return Results.Problem(statusCode: 409, title: "Nicht mehr im Entwurf",
                    detail: "Nur Angebote im Status Entwurf können bearbeitet werden.");
            return Results.Ok(await repo.GetAsync(id, ct));
        });

        // D1b — Angebot als PDF (office-only). Jederzeit abrufbar; Entwürfe tragen im
        // PDF sichtbar den Vermerk ENTWURF. Angebot fremd/unbekannt ⇒ 404 (QuoteNotFound).
        api.MapGet("/{id:guid}/pdf", async (Guid id, QuotePdfService pdf, CancellationToken ct) =>
        {
            var bytes = await pdf.RenderAsync(id, ct);   // QuoteNotFoundException ⇒ 404 (Handler)
            return Results.File(bytes, "application/pdf", $"angebot-{id}.pdf");
        });

        // A2 (ADR-0069) — Angebot als PDF per E-Mail an die Kundschaft (office-only).
        // Empfänger optional (leer ⇒ Kunden-E-Mail); Testmodus leitet an die Betriebsadresse um.
        api.MapPost("/{id:guid}/email", async (
            Guid id, SendDocumentEmailRequest req, DocumentMailService mail, AuditLogger audit,
            HttpContext http, CancellationToken ct) =>
        {
            if (DocumentEmail.Validate(req) is { } problem) return problem;
            var r = await mail.SendAsync(DocumentKind.Quote, id, req.To, req.Subject.Trim(), req.Body, ct);
            return await DocumentEmail.FinishAsync(r, "quote", id, "Angebot", audit, http, ct);
        });

        api.MapPost("/{id:guid}/status", async (
            Guid id, SetQuoteStatusRequest req, QuoteRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (!EnumWire.TryParse(req.Status, out QuoteStatus to))
                return Validator.Single("status", "Ungültiger Status (draft, sent, accepted, rejected).");

            var ok = await repo.SetStatusAsync(id, to, ct);
            if (ok is null) return NotFound();
            if (ok == false)
                return Validator.Single("status", "Dieser Statuswechsel ist nicht erlaubt.");

            var q = await repo.GetAsync(id, ct);
            await audit.AppendAsync(http.ActorUserId(), "quote.status_changed", "quote", id.ToString(),
                $"Angebot Nr. {q!.Number}: Status auf {req.Status}.", ct);
            return Results.Ok(q);
        });
    }

    private static IResult NotFound()
        => Results.Problem(statusCode: 404, title: "Nicht gefunden", detail: "Angebot nicht gefunden.");
}
