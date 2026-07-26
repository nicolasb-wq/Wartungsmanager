using System.Text;
using Wm.Domain.Crm.Export;
using Wm.Domain.Crm.Import;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Crm;

public sealed record ImportResult(int Imported, int Skipped, IReadOnlyList<string> Errors);

/// <summary>B6 §9 — CSV-Export (Streaming, UTF-8-BOM, deutsches Excel) und -Import.</summary>
public static class CsvEndpoints
{
    public static void MapCsvEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/customers").RequireAuthorization();

        // GET /customers/export.csv — text/csv, UTF-8-BOM, CRLF (CsvExport erzeugt ;-getrennt).
        api.MapGet("/export.csv", async (CustomerRepository repo, HttpContext http, CancellationToken ct) =>
        {
            var customers = await repo.AllForExportAsync(ct);
            http.Response.ContentType = "text/csv; charset=utf-8";
            http.Response.Headers.ContentDisposition = "attachment; filename=\"kunden.csv\"";

            await http.Response.Body.WriteAsync(Encoding.UTF8.GetPreamble(), ct);   // BOM fürs Excel
            await using var writer = new StreamWriter(http.Response.Body, new UTF8Encoding(false));
            foreach (var line in CustomerCsvExport.Render(customers))   // lazy je Zeile
                await writer.WriteAsync(line + "\r\n");
            await writer.FlushAsync(ct);
        }).RequireAuthorization("office");
        // Prüfbefund P-02: Der Export zieht den KOMPLETTEN Kundenstamm (Name, E-Mail, Telefon,
        // Anschrift, Notizen) ungepaged in einem Aufruf. Das ist Büro-Arbeit — der Import verlangt
        // schon immer "office", der Export war versehentlich für jede eingeloggte Rolle offen.
        // Techniker sehen Kundendaten weiterhin einzeln über die Liste/Kundenakte (Feldarbeit).

        // POST /customers/import — multipart, {imported, skipped, errors[]}
        api.MapPost("/import", async (IFormFile file, CustomerImportRepository repo, CancellationToken ct) =>
        {
            if (file is null || file.Length == 0)
                return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                    title: "Import fehlgeschlagen", detail: "Es wurde keine Datei übermittelt.");

            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);

            CsvReader.CsvTable table;
            CustomerImport.Field[] mapping;
            CustomerImport.ValidationReport report;
            try
            {
                table = CsvReader.Parse(ms.ToArray());
                mapping = CustomerImport.SuggestMapping(table.Header);
                report = CustomerImport.Validate(table, mapping);
            }
            // Zweitprüfung Etappe 1 (Z-07): InvalidDataException fehlte hier. CsvReader.Parse wirft sie
            // bei einer Datei ohne Datenzeilen — kein ArgumentException, also fiel sie durch bis zum
            // Sammelfall „Interner Fehler" (500). Auslöser ist reine Nutzereingabe: eine Datei mit nur
            // Leerzeilen oder eine versehentlich gewählte Nicht-CSV. Beides ist ein Eingabefehler.
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
            {
                // z. B. kein Name/Kunde-Feld erkennbar, oder gar keine Datenzeilen
                return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                    title: "Import fehlgeschlagen", detail: ex.Message);
            }

            var (imported, skippedDuplicates) = await repo.PersistAsync(report.Valid, ct);
            var errors = report.Errors.Concat(report.Warnings)
                .OrderBy(i => i.RowNumber)
                .Select(i => $"Zeile {i.RowNumber} ({i.Column}): {i.Message}")
                .ToList();
            return Results.Ok(new ImportResult(
                imported, skippedDuplicates + report.Errors.Count, errors));
        }).DisableAntiforgery().RequireAuthorization("office");   // Massenimport ist Büro (ADR-0014)
    }
}
