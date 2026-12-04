namespace MultiKoop.Api.Common;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public static class Paging
{
    public const int MaxPageSize = 100;
    public static int NormalizePage(int page) => Math.Max(1, page);
    public static int NormalizePageSize(int size) => Math.Clamp(size <= 0 ? 20 : size, 1, MaxPageSize);

    /// <summary>ILIKE için % _ \ karakterlerini kaçırır.</summary>
    public static string LikePattern(string search) =>
        "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
