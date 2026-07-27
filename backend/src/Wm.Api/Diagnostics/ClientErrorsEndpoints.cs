namespace Wm.Api.Diagnostics;

/// <summary>
/// Client-Fehler-Telemetrie (FE-L15): nimmt Render-Abstürze aus dem Frontend-ErrorBoundary
/// entgegen und schreibt sie ins SERVER-LOG. Bewusst KEINE Datenbank-Ablage — beim
/// selbstgehosteten Einzelbetrieb ist der Betreiber der Verantwortliche, das Log liegt auf
/// seiner Infrastruktur und unterliegt seiner Aufbewahrung; ein neuer PII-tragender
/// Datenbestand mit RLS/Retention wäre unnötige Angriffs-/Datenfläche.
///
/// ANONYM (der Boundary kann VOR dem Login feuern) und eng pro-IP begrenzt (Program.cs,
/// „clienterr-ip"). Alle Felder werden hart gekürzt, damit ein Client das Log nicht sprengt.
/// </summary>
public static class ClientErrorsEndpoints
{
    /// <summary>Meldung des Frontend-ErrorBoundary. Alle Felder optional/best-effort.</summary>
    public sealed record ClientErrorReport(
        string? Message, string? Stack, string? ComponentStack, string? Url, string? AppVersion);

    private static string Kurz(string? s, int max) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max] + "…");

    public static void MapClientErrorsEndpoints(this IEndpointRouteBuilder app)
    {
        // BEWUSST ohne RequireAuthorization: ein Render-Absturz kann vor der Anmeldung
        // passieren, und die Meldung darf dann nicht selbst an fehlender Auth scheitern.
        app.MapPost("/api/v1/client-errors", (
            ClientErrorReport report,
            ILogger<ClientErrorMarker> logger,
            HttpContext http) =>
        {
            var ua = Kurz(http.Request.Headers.UserAgent.ToString(), 256);
            // Strukturiert und gekürzt loggen; kein Roh-Objekt, keine DB.
            logger.LogWarning(
                "Client-Render-Fehler: {Message} | url={Url} appVersion={AppVersion} ua={UserAgent}\n"
                + "stack={Stack}\ncomponentStack={ComponentStack}",
                Kurz(report.Message, 500), Kurz(report.Url, 300), Kurz(report.AppVersion, 60), ua,
                Kurz(report.Stack, 4000), Kurz(report.ComponentStack, 4000));
            return Results.NoContent();
        });
    }

    /// <summary>Kategorie-Marker für den Logger (stabiler Log-Kategoriename).</summary>
    public sealed class ClientErrorMarker;
}
