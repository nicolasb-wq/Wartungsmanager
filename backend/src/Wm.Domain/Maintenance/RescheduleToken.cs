using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Wm.Domain.Maintenance;

/// <summary>
/// ADR-0049 — signierter Token für den login-losen Verschiebe-Link.
///
/// Z-5 (Erstprüfung, umgesetzt in Etappe 6): Der Token hatte weder Ablauf noch Widerruf.
/// Wer den Link einmal hatte — weitergeleitete Mail, Postfach-Backup, Blick über die
/// Schulter — konnte die Termindaten dieses Kunden auf UNBESTIMMTE Zeit einsehen. Es gab
/// keinen Weg, einen einmal verschickten Link wieder abzuschalten.
///
/// FORMAT v2:  "r2.{taskId:N}.{iat:x}.{sig}"   — sig = HMAC-SHA256 über "r2.{taskId:N}.{iat:x}"
///   * iat = Ausstellzeitpunkt als Unix-Sekunden (hex). Der Ablauf steckt damit IM Token
///     und braucht keinen Datenbankzugriff.
///   * Das Präfix „r2" ist MITSIGNIERT. Ohne es wäre die signierte Zeichenkette
///     „{guid}.{zahl}" — genau die Form des Feed-Tokens („{user}.{ver}"), beide mit
///     demselben Geheimnis. Ein Feed-Token hätte hier also eine gültige Signatur ergeben.
///     Mit dem Präfix können die beiden Namensräume sich nicht überschneiden.
///
/// FORMAT v1 (alt): "{taskId:N}.{sig}" — kein Ablauf, kein Ausstellzeitpunkt. Wird während
/// der Übergangsfrist weiter akzeptiert, damit bereits verschickte Erinnerungs-Mails nicht
/// über Nacht tote Links enthalten. Danach abschaltbar (Reschedule:AcceptLegacyTokens).
/// </summary>
public static class RescheduleToken
{
    private const string V2Prefix = "r2";

    /// <summary>Ergebnis der Prüfung. <paramref name="IssuedAt"/> ist bei Alt-Token null —
    /// ein solcher Token kann sein Alter nicht belegen.</summary>
    public readonly record struct Parsed(Guid TaskId, DateTimeOffset? IssuedAt)
    {
        public bool IsLegacy => IssuedAt is null;
    }

    /// <summary>Aktuelles Format (v2) mit Ausstellzeitpunkt.</summary>
    public static string Create(Guid taskId, byte[] secret, DateTimeOffset issuedAt)
    {
        var payload = $"{V2Prefix}.{taskId:N}.{issuedAt.ToUnixTimeSeconds():x}";
        return $"{payload}.{Sign(payload, secret)}";
    }

    /// <summary>Altes Format (v1) — NUR für Tests der Übergangsfrist. Nicht mehr ausstellen.</summary>
    public static string CreateLegacy(Guid taskId, byte[] secret)
    {
        var payload = taskId.ToString("N");
        return $"{payload}.{Sign(payload, secret)}";
    }

    /// <summary>
    /// Prüft Signatur und Ablauf. Liefert null, wenn der Token ungültig, abgelaufen oder
    /// (bei abgeschaltetem Alt-Format) nicht mehr zulässig ist.
    /// Der WIDERRUF wird hier NICHT geprüft — dafür fehlt der Datenbankstand; das macht
    /// <see cref="CustomerRescheduleService"/> mit dem Wasserzeichen der Aufgabe.
    /// </summary>
    public static Parsed? TryValidate(
        string token, byte[] secret, DateTimeOffset now, TimeSpan lifetime, bool acceptLegacy)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var parts = token.Split('.');

        if (parts.Length == 4 && parts[0] == V2Prefix)
        {
            if (!Guid.TryParseExact(parts[1], "N", out var taskId)) return null;
            if (!long.TryParse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var iatUnix))
                return null;
            if (!SignatureOk($"{parts[0]}.{parts[1]}.{parts[2]}", parts[3], secret)) return null;

            var issuedAt = DateTimeOffset.FromUnixTimeSeconds(iatUnix);
            // Abgelaufen — und ebenso ein Token, der aus der Zukunft stammt (verstellte Uhr
            // beim Ausstellen oder Basteln am Zeitstempel). Beides fail-closed.
            if (now > issuedAt + lifetime || issuedAt > now + TimeSpan.FromDays(1)) return null;
            return new Parsed(taskId, issuedAt);
        }

        if (parts.Length == 2 && acceptLegacy)
        {
            if (!Guid.TryParseExact(parts[0], "N", out var taskId)) return null;
            if (!SignatureOk(parts[0], parts[1], secret)) return null;
            return new Parsed(taskId, null);
        }

        return null;
    }

    /// <summary>Konstantzeit-Vergleich gegen Timing-Angriffe (wie IcsFeedToken).</summary>
    private static bool SignatureOk(string payload, string given, byte[] secret)
        => CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Sign(payload, secret)), Encoding.ASCII.GetBytes(given));

    private static string Sign(string payload, byte[] secret)
        => Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(payload)))
                  .ToLowerInvariant();
}

/// <summary>
/// ADR-0049 (Etappe ②b) — baut den öffentlichen Verschiebe-Link für die Erinnerungs-Mail.
/// Die SPA-Seite liegt unter „{baseUrl}/termin/{token}" (der API-Endpunkt heißt
/// /reschedule; die Trennung ist bewusst, siehe Caddyfile). Rein/testbar; die
/// öffentliche Basis-URL kommt aus der Konfiguration (App:PublicBaseUrl), da die Mail
/// aus einem Hintergrund-Job ohne HTTP-Request stammt.
/// </summary>
public static class RescheduleLink
{
    public static string For(string publicBaseUrl, Guid taskId, byte[] secret, DateTimeOffset issuedAt)
        => $"{publicBaseUrl.TrimEnd('/')}/termin/{RescheduleToken.Create(taskId, secret, issuedAt)}";
}
