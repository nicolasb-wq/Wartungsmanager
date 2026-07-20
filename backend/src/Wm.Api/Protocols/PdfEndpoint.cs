using Wm.Infrastructure.Pdf;

namespace Wm.Api.Protocols;

/// <summary>C2 — PDF-Download des abgeschlossenen Protokolls (Vertrag AP 8).</summary>
public static class PdfEndpoint
{
    public static void MapPdfEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/protocols/{id:guid}/pdf", async (
            Guid id, ProtocolPdfService service, CancellationToken ct) =>
        {
            // Not-Found/Not-Completed werfen ⇒ Handler übersetzt in 404/409.
            var pdf = await service.GetOrRenderAsync(id, ct);
            return Results.File(pdf, "application/pdf", $"protokoll-{id}.pdf");
        }).RequireAuthorization();
    }
}
