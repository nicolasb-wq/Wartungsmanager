using Wm.Api.Common;
using Wm.Infrastructure.Audit;
using Wm.Infrastructure.Mail;

namespace Wm.Api.Sales;

/// <summary>A2 (ADR-0069) — Anfrage „Beleg per E-Mail": optionaler Empfänger (leer ⇒
/// hinterlegte Kunden-E-Mail), Betreff + Nachricht (vom Büro bearbeitbar).</summary>
public sealed record SendDocumentEmailRequest(string? To, string Subject, string Body);

/// <summary>Gemeinsame Validierung + Ergebnis-/Audit-Abbildung für den Beleg-Mailversand
/// (Angebot und Rechnung teilen sich die Mechanik).</summary>
public static class DocumentEmail
{
    private const int MaxSubject = 200;
    private const int MaxBody = 5000;

    /// <summary>Prüft die Eingabe; null ⇒ ok, sonst ein Problem-Result (422).</summary>
    public static IResult? Validate(SendDocumentEmailRequest req)
    {
        var v = new Validator();
        v.Check(!string.IsNullOrWhiteSpace(req.Subject) && req.Subject.Length <= MaxSubject,
            "subject", $"Betreff fehlt oder ist zu lang (max. {MaxSubject}).");
        v.Check(!string.IsNullOrWhiteSpace(req.Body) && req.Body.Length <= MaxBody,
            "body", $"Nachricht fehlt oder ist zu lang (max. {MaxBody}).");
        v.Check(string.IsNullOrWhiteSpace(req.To) || LooksLikeEmail(req.To!),
            "to", "Bitte eine gültige E-Mail-Adresse angeben.");
        return v.ToResult();
    }

    /// <summary>Bildet das Versand-Ergebnis auf eine HTTP-Antwort ab und schreibt bei
    /// Erfolg einen Audit-Eintrag (<paramref name="entity"/> = „quote"/„invoice").</summary>
    public static async Task<IResult> FinishAsync(
        DocumentMailResult r, string entity, Guid id, string label,
        AuditLogger audit, HttpContext http, CancellationToken ct)
    {
        switch (r.Status)
        {
            case DocumentMailStatus.NotFound:
                return Results.Problem(statusCode: 404, title: "Nicht gefunden",
                    detail: $"{label} nicht gefunden.");
            case DocumentMailStatus.NoRecipient:
                return Results.Problem(statusCode: 422, title: "Keine Empfängeradresse",
                    detail: "Keine E-Mail-Adresse: bitte eine Adresse angeben oder beim Kunden hinterlegen. "
                          + "(Im Testmodus wird die Betriebsadresse verwendet — bitte in den Einstellungen hinterlegen.)");
            // P-17: Freie Wunschadressen sind nicht mehr erlaubt (Missbrauch als Mail-Relay).
            case DocumentMailStatus.RecipientNotAllowed:
                return Results.Problem(statusCode: 422, title: "Empfänger nicht zulässig",
                    detail: "Es kann nur an die beim Kunden hinterlegte E-Mail-Adresse oder an die "
                          + "Betriebsadresse gesendet werden. Bitte die gewünschte Adresse beim Kunden "
                          + "eintragen und erneut senden.");
            default:
                var testMode = r.Status == DocumentMailStatus.RedirectedTestMode;
                // Z-02: Ohne SMTP schreibt der Fallback die Mail nur ins Log. Das Protokoll darf dann
                // keine Zustellung behaupten — es benennt den Unterschied.
                var vermerk = r.RealDelivery ? "" : " [nur protokolliert — kein SMTP konfiguriert]";
                await audit.AppendAsync(http.ActorUserId(), $"{entity}.emailed", entity, id.ToString(),
                    (testMode
                        ? $"{label} per E-Mail (Testmodus → {r.SentTo})."
                        : $"{label} per E-Mail an {r.SentTo}.") + vermerk, ct);
                return Results.Ok(new { sentTo = r.SentTo, testMode });
        }
    }

    private static bool LooksLikeEmail(string s)
    {
        var at = s.IndexOf('@');
        return at > 0 && at < s.Length - 1 && !s.Contains(' ');
    }
}
