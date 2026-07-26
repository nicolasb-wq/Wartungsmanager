using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wm.Domain.Documents.Application;
using Wm.Domain.Maintenance;
using Wm.Infrastructure.Auth;

namespace Wm.Api.Common;

/// <summary>
/// B6 — Zentrales Exception→RFC-7807-Mapping (Vertrag „Statuscode-Mapping").
/// Ein Ort für die Übersetzung; Endpoints werfen Domänen-Exceptions und kümmern
/// sich nicht um HTTP-Codes. Deutsche detail-Texte (Endnutzer = Handwerksbetriebe);
/// bei 500 wird bewusst KEIN Detail nach außen gegeben.
/// </summary>
public sealed class DomainExceptionHandler(
    IProblemDetailsService problems, ILogger<DomainExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext http, Exception exception, CancellationToken ct)
    {
        var (status, detail, title) = Map(exception);

        if (status == StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Unbehandelte Ausnahme im Request {Path}", http.Request.Path);

        http.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = exception,
            ProblemDetails = new ProblemDetails { Status = status, Title = title, Detail = detail },
        });
    }

    private static (int Status, string? Detail, string Title) Map(Exception ex)
    {
        // EF wickelt DB-Fehler ein — auspacken, damit die PostgresException-Regeln greifen.
        var pg = ex as PostgresException
                 ?? (ex as DbUpdateException)?.InnerException as PostgresException;

        return ex switch
        {
            InvalidTransitionException or InvalidDefectTransitionException
                => (StatusCodes.Status409Conflict, ex.Message, "Statusübergang nicht erlaubt"),
            Wm.Domain.Maintenance.Application.TaskStatusConflictException
            or Wm.Domain.Documents.Application.ProtocolNotDraftException
                // Nebenläufiger Statuswechsel / paralleler Doppel-Complete (Race-Verlierer).
                => (StatusCodes.Status409Conflict, ex.Message, "Nebenläufiger Konflikt"),
            ProtocolIncompleteException
                => (StatusCodes.Status422UnprocessableEntity, ex.Message, "Protokoll unvollständig"),
            Wm.Infrastructure.Pdf.ProtocolNotCompletedException
                => (StatusCodes.Status409Conflict, ex.Message, "Kein PDF verfügbar"),
            // Zweitprüfung Etappe 0: PDF-Erzeugung nicht verfügbar (Chromium fehlt/stürzt ab,
            // Render-Timeout). Vorher schlug das als nacktes 500 „Interner Fehler" durch — und weil
            // der komplette Beleg-Mailweg (Angebot, Rechnung, JEDE Mahnung) daran hängt, traf es
            // nicht nur den Download. 503 sagt korrekt: Anfrage war in Ordnung, der Dienst kann
            // gerade nicht, ein späterer Versuch kann klappen.
            Wm.Infrastructure.Pdf.PdfRendererUnavailableException
                => (StatusCodes.Status503ServiceUnavailable, ex.Message, "PDF-Erzeugung nicht verfügbar"),
            DuplicateEmailException
                => (StatusCodes.Status409Conflict, ex.Message, "E-Mail bereits vergeben"),
            _ when ex.GetType().Name.EndsWith("NotFoundException", StringComparison.Ordinal)
                => (StatusCodes.Status404NotFound, ex.Message, "Nicht gefunden"),
            _ when pg is { SqlState: PostgresErrorCodes.RaiseException }
                // Freeze-Trigger (008/009): deutsche Trigger-Meldung durchreichen.
                => (StatusCodes.Status409Conflict, pg.MessageText, "Nicht mehr änderbar"),
            _ when pg is { SqlState: PostgresErrorCodes.UniqueViolation }
                => (StatusCodes.Status409Conflict,
                    "Der Datensatz verletzt eine Eindeutigkeitsregel.", "Konflikt"),
            _ when pg is { SqlState: PostgresErrorCodes.ExclusionViolation }
                // Techniker-Überlappung (Migration 017). Der Scheduling-Adapter fängt
                // das normalerweise per-Position ab; hier als Sicherheitsnetz für
                // jeden anderen Pfad, der eine Doppelbuchung versuchen würde.
                => (StatusCodes.Status409Conflict,
                    "Terminkonflikt: Der Techniker ist in diesem Zeitfenster bereits verplant.",
                    "Terminkonflikt"),
            _ => (StatusCodes.Status500InternalServerError, null, "Interner Fehler"),
        };
    }
}
