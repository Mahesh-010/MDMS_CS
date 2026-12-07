namespace MDMS.API.Controllers;

internal static class PagedQuery
{
    public static bool Valid(int page, int pageSize) => page >= 1 && pageSize is >= 1 and <= 100;

    public static string ContainsPattern(string value)
    {
        var escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        return $"%{escaped}%";
    }

    public static int SelectedPage(int requestedPage, int pageSize, int totalCount) =>
        Math.Min(requestedPage, Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize)));
}
