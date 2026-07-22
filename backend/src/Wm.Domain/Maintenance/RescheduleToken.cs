using System.Security.Cryptography;
using System.Text;

namespace Wm.Domain.Maintenance;

/// <summary>
/// ADR-0049 — signierter Token für den login-losen Verschiebe-Link (Etappe ②).
/// HMAC-SHA256 über die Aufgaben-Id; dasselbe Geheimnis wie der ICS-Feed (Feed:Secret).
/// Struktur „{taskId:N}.{sig}" (2 Teile) ist eindeutig vom Feed-Token („{user}.{ver}.{sig}",
/// 3 Teile) unterscheidbar — kein Cross-Validieren möglich.
/// </summary>
public static class RescheduleToken
{
    public static string Create(Guid taskId, byte[] secret)
    {
        var payload = taskId.ToString("N");
        return $"{payload}.{Sign(payload, secret)}";
    }

    public static bool TryValidate(string token, byte[] secret, out Guid taskId)
    {
        taskId = default;
        var parts = token.Split('.');
        if (parts.Length != 2) return false;
        if (!Guid.TryParseExact(parts[0], "N", out taskId)) return false;
        var expected = Sign(parts[0], secret);
        // Konstantzeit-Vergleich gegen Timing-Angriffe (wie IcsFeedToken).
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[1]));
    }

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
    public static string For(string publicBaseUrl, Guid taskId, byte[] secret)
        => $"{publicBaseUrl.TrimEnd('/')}/termin/{RescheduleToken.Create(taskId, secret)}";
}
