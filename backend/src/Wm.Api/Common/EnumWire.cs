using System.Text.Json;

namespace Wm.Api.Common;

/// <summary>
/// snake_case_lower-Drahtform für Enums — identisch zum globalen
/// JsonStringEnumConverter(SnakeCaseLower). Für Query-Parameter (die NICHT durch
/// den JSON-Converter laufen), z. B. ?status=in_progress.
/// </summary>
public static class EnumWire
{
    public static string ToWire<T>(T value) where T : struct, Enum
        => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    public static bool TryParse<T>(string? s, out T value) where T : struct, Enum
    {
        if (!string.IsNullOrEmpty(s))
            foreach (var v in Enum.GetValues<T>())
                if (ToWire(v) == s) { value = v; return true; }
        value = default;
        return false;
    }
}
