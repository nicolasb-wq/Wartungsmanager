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
            // CC-1: Zwei Personen beanspruchen dasselbe Konto (WM-IDMAP §23 Fall 7) —
            // ausdrücklich unzulässig. 409 statt stillem Umhängen: ein Umhängen wäre eine
            // Historienfälschung und muss als KORREKTUR aufgerufen werden.
            Wm.Infrastructure.Repositories.MappingConflictException
                => (StatusCodes.Status409Conflict, ex.Message, "Identitätszuordnung im Konflikt"),
            Wm.Infrastructure.Pdf.ProtocolNotCompletedException
                => (StatusCodes.Status409Conflict, ex.Message, "Kein PDF verfügbar"),
            // Zweitprüfung Etappe 0: PDF-Erzeugung nicht verfügbar (Chromium fehlt/stürzt ab,
            // Render-Timeout). Vorher schlug das als nacktes 500 „Interner Fehler" durch — und weil
            // der komplette Beleg-Mailweg (Angebot, Rechnung, JEDE Mahnung) daran hängt, traf es
            // nicht nur den Download. 503 sagt korrekt: Anfrage war in Ordnung, der Dienst kann
            // gerade nicht, ein späterer Versuch kann klappen.
            Wm.Infrastructure.Pdf.PdfRendererUnavailableException
                => (StatusCodes.Status503ServiceUnavailable, ex.Message, "PDF-Erzeugung nicht verfügbar"),
            // Zweitprüfung Etappe 1 (Z-04): die Zwillings-Abhängigkeit im selben Codepfad. MailKit-
            // Ausnahmen (Verbindung, Anmeldung, abgelehnter Empfänger) schlugen als nacktes 500 durch,
            // ohne Detail — vom Programmfehler nicht zu unterscheiden. Betroffen war JEDER Belegversand
            // und JEDE Mahnung. 503 ist richtig: die Anfrage war in Ordnung, und weil der Mahnstand
            // erst NACH erfolgreichem Versand fortgeschrieben wird, ist ein erneuter Versuch korrekt.
            Wm.Infrastructure.Mail.MailUnavailableException
                => (StatusCodes.Status503ServiceUnavailable, ex.Message, "E-Mail-Versand nicht verfügbar"),
            DuplicateEmailException
                => (StatusCodes.Status409Conflict, ex.Message, "E-Mail bereits vergeben"),
            // Letzter-Admin-Schutz (V2-B7): ein Betrieb darf nie ohne aktiven Admin dastehen.
            Wm.Infrastructure.Auth.LastAdminException
                => (StatusCodes.Status409Conflict, ex.Message, "Letzter Administrator"),
            // Etappe B: Kundenzugang. „Bereits verknüpft" ist ein Konflikt; ein Rollenwechsel
            // zu/von Kunde über die normale Änderung ist ein Eingabefehler (422). „Kunde nicht
            // gefunden" fällt über die generische *NotFoundException-Regel unten auf 404.
            Wm.Infrastructure.Auth.CustomerAlreadyLinkedException
                => (StatusCodes.Status409Conflict, ex.Message, "Zugang existiert bereits"),
            Wm.Infrastructure.Auth.KundeRoleTransitionException
                => (StatusCodes.Status422UnprocessableEntity, ex.Message, "Rolle nicht änderbar"),
            _ when ex.GetType().Name.EndsWith("NotFoundException", StringComparison.Ordinal)
                => (StatusCodes.Status404NotFound, ex.Message, "Nicht gefunden"),
            _ when pg is { SqlState: PostgresErrorCodes.RaiseException }
                // Freeze-Trigger (008/009): deutsche Trigger-Meldung durchreichen.
                => (StatusCodes.Status409Conflict, pg.MessageText, "Nicht mehr änderbar"),
            _ when pg is { SqlState: PostgresErrorCodes.UniqueViolation }
                => (StatusCodes.Status409Conflict,
                    "Der Datensatz verletzt eine Eindeutigkeitsregel.", "Konflikt"),
            // Zweitprüfung Etappe 1 (Z-01) — Sicherheitsnetz für Fremdschlüssel. Die Schreibwege
            // lösen ihre Verweise jetzt selbst gegen den eigenen Bestand auf; kommt trotzdem eine
            // 23503 durch (Rennen: das Ziel wird zwischen Prüfung und INSERT gelöscht, oder ein
            // künftiger Pfad vergisst die Prüfung), ist das ein EINGABEFEHLER und kein Serverfehler.
            // Bewusst OHNE Nennung des Constraints/der Tabelle: eine 23503 unterscheidet „gibt es
            // nirgends" von „gibt es bei einem anderen Betrieb" nicht, also darf die Antwort das
            // auch nicht — sonst ist der Statuscode ein Existenz-Orakel über fremde Bestände.
            _ when pg is { SqlState: PostgresErrorCodes.ForeignKeyViolation }
                => (StatusCodes.Status422UnprocessableEntity,
                    "Ein mitgeschickter Verweis zeigt auf einen Datensatz, den es hier nicht gibt.",
                    "Verweis ungültig"),
            // Abgebrochene Anfrage (Nutzer schließt den Tab, Client-Timeout). Das ist KEIN
            // Programmfehler: als 500 landete jeder Abbruch mit „Unhandled Exception" im Fehlerlog
            // und verwässerte die echten Fehler — bei PDF-Wartezeiten bis 60 s passiert das oft.
            OperationCanceledException
                => (499, "Die Anfrage wurde abgebrochen.", "Abgebrochen"),
            // Vorübergehende DB-Zustände (Serialisierungsfehler, Deadlock, zu viele Verbindungen,
            // Herunterfahren). Genau die Fälle, in denen ein späterer Versuch klappt — 503 sagt das,
            // 500 behauptet einen Defekt.
            _ when pg is { SqlState: PostgresErrorCodes.SerializationFailure
                                     or PostgresErrorCodes.DeadlockDetected
                                     or PostgresErrorCodes.TooManyConnections
                                     or PostgresErrorCodes.CannotConnectNow
                                     or PostgresErrorCodes.AdminShutdown }
                => (StatusCodes.Status503ServiceUnavailable,
                    "Die Datenbank ist gerade überlastet. Bitte in einem Moment erneut versuchen.",
                    "Vorübergehend nicht verfügbar"),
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
