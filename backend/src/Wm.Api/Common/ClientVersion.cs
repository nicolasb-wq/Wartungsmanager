namespace Wm.Api.Common;

/// <summary>
/// Stufe-1 (Multi-Plattform): Vergleich von Client-Versionen für das Min-Client-Gate.
/// Sobald native Apps im Umlauf sind, kann der Server einer zu alten App mit
/// 426 „Update erforderlich" antworten. Absichtlich fail-open: ein fehlender oder
/// kaputt formatierter Header sperrt NICHT aus (der Web-Client sendet gar keinen).
/// </summary>
public static class ClientVersion
{
    /// <summary>true, wenn <paramref name="client"/> STRENG kleiner als
    /// <paramref name="min"/> ist. Nicht-parsebare Eingaben ⇒ false (nicht sperren).</summary>
    public static bool IsBelow(string? client, string? min)
    {
        if (!TryParse(client, out var c) || !TryParse(min, out var m)) return false;
        for (var i = 0; i < 3; i++)
            if (c[i] != m[i]) return c[i] < m[i];
        return false;
    }

    /// <summary>„1.2.3" / „1.2" / „2" → [1,2,3] / [1,2,0] / [2,0,0]. Rest ⇒ false.</summary>
    private static bool TryParse(string? v, out int[] parts)
    {
        parts = new int[3];
        if (string.IsNullOrWhiteSpace(v)) return false;
        var seg = v.Trim().Split('.');
        if (seg.Length is 0 or > 3) return false;
        for (var i = 0; i < seg.Length; i++)
            if (!int.TryParse(seg[i], out parts[i]) || parts[i] < 0) return false;
        return true;
    }
}
