namespace Wm.Api.Common;

/// <summary>
/// Vertrag §3: Katalogsuche normalisiert Umlaute/ß — MUSS 1:1 dem Frontend-Mock
/// `normalizeForSearch` (mockAssets.ts) entsprechen, sonst driften Server- und
/// Mock-Trefferliste. lowercase + ä→a, ö→o, ü→u, ß→ss.
/// </summary>
public static class SearchNormalization
{
    public static string Normalize(string s)
        => s.ToLowerInvariant()
            .Replace("ä", "a").Replace("ö", "o").Replace("ü", "u").Replace("ß", "ss");
}
