namespace Wm.Api.Common;

/// <summary>Frontend `Paged<T>` (types.ts): items + page + pageSize + total.</summary>
public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary>
/// Query-Parameter für Listenendpoints. pageSize wird auf 1–100 geklemmt
/// (Vertrag-Konvention), page auf ≥ 1.
/// </summary>
public readonly record struct PageParams(int Page, int PageSize)
{
    public static PageParams From(int? page, int? pageSize)
        => new(Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 20, 1, 100));

    public int Skip => (Page - 1) * PageSize;
}
