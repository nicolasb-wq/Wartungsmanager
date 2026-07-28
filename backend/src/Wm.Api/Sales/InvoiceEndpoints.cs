using Wm.Api.Common;
using Wm.Domain.Sales;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Mail;
using Wm.Infrastructure.Pdf;
using Wm.Infrastructure.Repositories;

namespace Wm.Api.Sales;

public sealed record CreateInvoiceRequest(Guid? CustomerId, Guid? SourceQuoteId, string? Title);
public sealed record InvoiceLineDto(string Description, decimal Quantity, int UnitPriceCents, Guid? SourceMaterialId);
public sealed record UpdateInvoiceRequest(string? Title, string? Notes, IReadOnlyList<InvoiceLineDto>? Lines);
public sealed record SetInvoiceStatusRequest(string Status);
public sealed record AddPaymentRequest(int AmountCents, DateOnly? PaidOn, string? Note);

/// <summary>
/// D2 (ADR-0063) — Rechnungen (office-only). Erstellen (aus einem angenommenen Angebot ODER frei
/// für einen Kunden), Liste, Detail, Entwurf bearbeiten, Statuswechsel. Fortlaufende Nummer +
/// Rechnungsdatum + Fälligkeit entstehen bei „gestellt". Kein PDF (Folgeschritt D2b).
/// </summary>
public static class InvoiceEndpoints
{
    public static void MapInvoiceEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/invoices").RequireAuthorization("billing");

        api.MapGet("/", async (int? page, int? pageSize, InvoiceRepository repo, CancellationToken ct) =>
        {
            var p = PageParams.From(page, pageSize);
            var items = await repo.ListAsync((p.Page - 1) * p.PageSize, p.PageSize, ct);
            return Results.Ok(new Paged<InvoiceListRow>(items, p.Page, p.PageSize, await repo.CountAsync(ct)));
        });

        // Offene Posten: gestellte, noch nicht bezahlte Rechnungen (überfällige zuerst) + Summen.
        api.MapGet("/open", async (InvoiceRepository repo, CancellationToken ct) =>
            Results.Ok(await repo.OpenItemsAsync(ct)));

        // Buchhaltungs-Export: alle echten Belege als CSV (deutsches Excel), optional je Jahr.
        api.MapGet("/export.csv", async (int? year, InvoiceRepository repo, HttpContext http, CancellationToken ct) =>
        {
            var rows = await repo.ForExportAsync(year, ct);
            http.Response.ContentType = "text/csv; charset=utf-8";
            var name = year is { } y ? $"rechnungen-{y}.csv" : "rechnungen.csv";
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"{name}\"";
            // CsvExport.Render trägt das BOM in der ersten Zeile; kein separates Preamble (kein Doppel-BOM).
            await using var writer = new StreamWriter(http.Response.Body, new System.Text.UTF8Encoding(false));
            foreach (var line in Wm.Domain.Sales.Export.InvoiceCsvExport.Render(rows))
                await writer.WriteAsync(line);
            await writer.FlushAsync(ct);
        });

        // Rechnungen eines Kunden (Kundenakte): Historie + offener Saldo.
        api.MapGet("/by-customer/{customerId:guid}", async (Guid customerId, InvoiceRepository repo, CancellationToken ct) =>
            Results.Ok(await repo.ByCustomerAsync(customerId, ct)));

        api.MapGet("/{id:guid}", async (Guid id, InvoiceRepository repo, CancellationToken ct) =>
        {
            var i = await repo.GetAsync(id, ct);
            return i is null ? NotFound() : Results.Ok(i);
        });

        api.MapPost("/", async (
            CreateInvoiceRequest req, InvoiceRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (req.CustomerId is null && req.SourceQuoteId is null)
                return Validator.Single("customerId", "Bitte einen Kunden wählen oder ein Angebot übernehmen.");

            var (error, id) = await repo.CreateAsync(req.CustomerId, req.SourceQuoteId, req.Title, ct);
            if (error != CreateInvoiceError.None || id is null)
                return error switch
                {
                    CreateInvoiceError.QuoteNotFound =>
                        Results.Problem(statusCode: 404, title: "Nicht gefunden", detail: "Angebot nicht gefunden."),
                    CreateInvoiceError.QuoteNotAccepted =>
                        Validator.Single("sourceQuoteId", "Nur ein angenommenes Angebot kann in eine Rechnung übernommen werden."),
                    CreateInvoiceError.QuoteAlreadyInvoiced =>
                        Validator.Single("sourceQuoteId", "Zu diesem Angebot besteht bereits eine Rechnung."),
                    _ => Validator.Single("customerId", "Kunde nicht gefunden."),
                };

            var inv = await repo.GetAsync(id.Value, ct);
            await audit.AppendAsync(http.ActorUserId(), "invoice.created", "invoice", id.Value.ToString(),
                $"Rechnungs-Entwurf für {inv!.CustomerName} angelegt ({inv.Lines.Count} Positionen).", ct);
            return Results.Created($"/api/v1/invoices/{id}", inv);
        });

        api.MapPut("/{id:guid}", async (
            Guid id, UpdateInvoiceRequest req, InvoiceRepository repo, CancellationToken ct) =>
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

            var mapped = (req.Lines ?? []).Select(l => new InvoiceLineInput(l.Description, l.Quantity, l.UnitPriceCents, l.SourceMaterialId)).ToList();
            switch (await repo.UpdateDraftAsync(id, req.Title, req.Notes, mapped, ct))
            {
                case UpdateInvoiceDraftResult.NotFound:
                    return NotFound();
                case UpdateInvoiceDraftResult.NotDraft:
                    return Results.Problem(statusCode: 409, title: "Nicht mehr im Entwurf",
                        detail: "Nur Rechnungen im Status Entwurf können bearbeitet werden.");
                case UpdateInvoiceDraftResult.UnknownMaterial:
                    // Z-01: fremder oder erfundener Artikel — vorher stillschweigend geschrieben bzw. 500.
                    return Validator.Single("lines", "Ein Artikel aus den Positionen gibt es nicht.");
            }
            return Results.Ok(await repo.GetAsync(id, ct));
        });

        // D2b — Rechnung als PDF (office-only). Entwürfe tragen den Vermerk ENTWURF,
        // stornierte STORNIERT. Fremd/unbekannt ⇒ 404 (InvoiceNotFoundException).
        api.MapGet("/{id:guid}/pdf", async (Guid id, InvoicePdfService pdf, CancellationToken ct) =>
        {
            var bytes = await pdf.RenderAsync(id, ct);   // InvoiceNotFoundException ⇒ 404 (Handler)
            return Results.File(bytes, "application/pdf", $"rechnung-{id}.pdf");
        });

        // A2 (ADR-0069) — Rechnung als PDF per E-Mail an die Kundschaft (office-only).
        // Empfänger optional (leer ⇒ Kunden-E-Mail); Testmodus leitet an die Betriebsadresse um.
        api.MapPost("/{id:guid}/email", async (
            Guid id, SendDocumentEmailRequest req, DocumentMailService mail, AuditLogger audit,
            HttpContext http, CancellationToken ct) =>
        {
            if (DocumentEmail.Validate(req) is { } problem) return problem;
            var r = await mail.SendAsync(DocumentKind.Invoice, id, req.To, req.Subject.Trim(), req.Body, ct);
            return await DocumentEmail.FinishAsync(r, "invoice", id, "Rechnung", audit, http, ct);
        });

        // Sammel-Mahnung (ADR-0075) — alle überfälligen Rechnungen auf einmal mahnen (office-only).
        api.MapPost("/reminders/run", async (
            InvoiceReminderService reminder, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var s = await reminder.RunOverdueRemindersAsync(ct);
            // Zweitprüfung Etappe 1 (Z-03) — Regression MEINES Etappe-0-Fixes: seit der Sammellauf
            // pro Rechnung abfängt, wird ein Totalausfall (Renderer/SMTP weg) nicht mehr als 500
            // sichtbar, sondern als HTTP 200 mit {total: 12, sent: 0, failed: 12}. Das Feld `failed`
            // stand aber weder im Protokolltext noch in der Oberfläche — aus einem lauten Fehler war
            // ein grüner Erfolgskasten geworden. ADR-0075 nennt `failed` ausdrücklich als Teil der
            // Zusammenfassung; hier war die Umsetzung schuldig geblieben.
            await audit.AppendAsync(http.ActorUserId(), "invoice.reminders_run", "invoice", "",
                $"Sammel-Mahnung: {s.Total} überfällig, {s.Sent + s.RedirectedTestMode} verschickt, "
                + $"{s.NoRecipient} ohne Empfänger, {s.Failed} fehlgeschlagen.", ct);
            return Results.Ok(s);
        });

        // Mahnwesen (ADR-0070) — manuell eine Mahnung zur überfälligen Rechnung senden (office-only).
        // Eskaliert die Mahnstufe, setzt die Mahngebühr und hängt das Rechnungs-PDF an; Testmodus
        // leitet an die Betriebsadresse um. Nicht gestellt/nicht überfällig ⇒ 409.
        api.MapPost("/{id:guid}/reminder", async (
            Guid id, SendDocumentEmailRequest req, InvoiceReminderService reminder, AuditLogger audit,
            HttpContext http, CancellationToken ct) =>
        {
            if (DocumentEmail.Validate(req) is { } problem) return problem;
            var r = await reminder.SendAsync(id, req.To, req.Subject.Trim(), req.Body, ct);
            switch (r.Status)
            {
                case ReminderStatus.NotFound:
                    return NotFound();
                case ReminderStatus.NotIssued:
                    return Results.Problem(statusCode: 409, title: "Nicht mahnbar",
                        detail: "Nur eine gestellte Rechnung kann gemahnt werden.");
                case ReminderStatus.NotOverdue:
                    return Results.Problem(statusCode: 409, title: "Noch nicht fällig",
                        detail: "Diese Rechnung ist noch nicht überfällig — eine Mahnung ist erst nach dem Fälligkeitsdatum sinnvoll.");
                case ReminderStatus.NoRecipient:
                    return Results.Problem(statusCode: 422, title: "Keine Empfängeradresse",
                        detail: "Keine E-Mail-Adresse: bitte eine Adresse angeben oder beim Kunden hinterlegen. "
                              + "(Im Testmodus wird die Betriebsadresse verwendet — bitte in den Einstellungen hinterlegen.)");
            }

            var testMode = r.Status == ReminderStatus.RedirectedTestMode;
            await audit.AppendAsync(http.ActorUserId(), "invoice.reminded", "invoice", id.ToString(),
                testMode
                    ? $"{r.StageLabel} verschickt (Testmodus → {r.SentTo})."
                    : $"{r.StageLabel} verschickt an {r.SentTo}.", ct);
            return Results.Ok(new
            {
                sentTo = r.SentTo, testMode, level = r.Level, stageLabel = r.StageLabel,
                feeCents = r.FeeCents, totalCents = r.TotalCents,
            });
        });

        // Zahlungen (ADR-0071) — Zahlungseingang (Teil/voll) erfassen (office-only). Deckt die Summe
        // die Forderung, wird die Rechnung automatisch „bezahlt". Entwurf/storniert ⇒ 409.
        api.MapPost("/{id:guid}/payments", async (
            Guid id, AddPaymentRequest req, InvoiceRepository repo, AuditLogger audit, HttpContext http,
            CancellationToken ct) =>
        {
            var today = Wm.Infrastructure.Common.WmTime.Today();
            var v = new Validator();
            v.Check(req.AmountCents > 0, "amountCents", "Der Betrag muss größer als 0 sein.");
            v.Check(req.AmountCents <= 100_000_000, "amountCents", "Der Betrag ist unplausibel hoch.");
            // v2-Fund V2-4: `paidOn` wanderte ungeprüft in den Buchungssatz und den CSV-Export.
            // Ein Zahlungsdatum in der Zukunft ist fachlich unmöglich — abweisen.
            v.Check(req.PaidOn is null || req.PaidOn <= today, "paidOn",
                "Das Zahlungsdatum darf nicht in der Zukunft liegen.");
            if (v.ToResult() is { } problem) return problem;
            var ok = await repo.AddPaymentAsync(id, req.AmountCents, req.PaidOn ?? today, req.Note, ct);
            if (ok is null) return NotFound();
            if (ok == false)
                return Results.Problem(statusCode: 409, title: "Nicht buchbar",
                    detail: "Zahlungen sind nur zu einer gestellten Rechnung möglich.");

            var inv = await repo.GetAsync(id, ct);
            await audit.AppendAsync(http.ActorUserId(), "invoice.payment_added", "invoice", id.ToString(),
                $"Zahlung {req.AmountCents} Cent erfasst (offen: {inv!.OpenCents}).", ct);
            return Results.Ok(inv);
        });

        api.MapDelete("/{id:guid}/payments/{paymentId:guid}", async (
            Guid id, Guid paymentId, InvoiceRepository repo, AuditLogger audit, HttpContext http,
            CancellationToken ct) =>
        {
            var ok = await repo.DeletePaymentAsync(id, paymentId, ct);
            if (ok is null) return NotFound();
            var inv = await repo.GetAsync(id, ct);
            await audit.AppendAsync(http.ActorUserId(), "invoice.payment_removed", "invoice", id.ToString(),
                $"Zahlung storniert (offen: {inv!.OpenCents}).", ct);
            return Results.Ok(inv);
        });

        api.MapPost("/{id:guid}/status", async (
            Guid id, SetInvoiceStatusRequest req, InvoiceRepository repo, AuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (!EnumWire.TryParse(req.Status, out InvoiceStatus to))
                return Validator.Single("status", "Ungültiger Status (draft, issued, paid, cancelled).");

            var result = await repo.SetStatusAsync(id, to, ct);
            switch (result)
            {
                case SetInvoiceStatusResult.NotFound: return NotFound();
                case SetInvoiceStatusResult.Forbidden: return Validator.Single("status", "Dieser Statuswechsel ist nicht erlaubt.");
                case SetInvoiceStatusResult.Empty:
                    return Validator.Single("status", "Eine Rechnung ohne Positionen kann nicht gestellt werden.");
            }

            var inv = await repo.GetAsync(id, ct);
            await audit.AppendAsync(http.ActorUserId(), "invoice.status_changed", "invoice", id.ToString(),
                $"Rechnung {(inv!.Number is { } n ? "Nr. " + n : "(Entwurf)")}: Status auf {req.Status}.", ct);
            return Results.Ok(inv);
        });
    }

    private static IResult NotFound()
        => Results.Problem(statusCode: 404, title: "Nicht gefunden", detail: "Rechnung nicht gefunden.");
}
